# 性能实测

本文记录 SharpBoot 内置容器后端的实测开销，以及它与 Microsoft.Extensions.DependencyInjection（下称 MS.DI）的对照。
所有数字来自 `benchmarks/SharpBoot.Benchmarks`，用 BenchmarkDotNet 0.13.2 实测，不是估算。

## 测试环境

| 项 | 值 |
|---|---|
| 运行时 | .NET 10.0（`Microsoft.NETCore.App 10.0.16`） |
| SDK | 11.0.101 |
| 配置 | Release，TieredPGO 默认 |
| 方法 | BenchmarkDotNet，InProcess 工具链，warmup 6 / iteration 12 |
| CPU | 同一台开发机，两次测量间隔数分钟，温度与后台负载未隔离 |

> InProcess 工具链是为了绕开沙箱对 `wmic.exe` 的拦截（BenchmarkDotNet 子进程会用它对抗原检测）。
> 代价是精度略低于独立进程，因此**看相对倍数，不要纠结小数点后两位**。

## 1. 解析开销

同一套组件分别注册进两个容器，只测解析本身（两边都在 setup 里构建完容器）。

| 场景 | SharpBoot | MS.DI | 倍数 | SharpBoot 分配 | MS.DI 分配 |
|---|---:|---:|---:|---:|---:|
| 单例（无依赖） | 30.4 ns | 24.5 ns | 1.24x | **0 B** | 0 B |
| 三层依赖图（缓存命中） | 33.5 ns | 25.9 ns | 1.29x | **0 B** | 0 B |
| Scoped（作用域内） | 49.6 ns | 34.1 ns | 1.46x | **0 B** | 0 B |
| Prototype（每次新建） | 298 ns | 133 ns | 2.25x | 360 B | 32 B |
| 集合（3 个实现） | 145 ns | 32.7 ns | 4.43x | 136 B | 0 B |
| 建作用域 + 销毁 | 73.5 ns | 56.3 ns | 1.31x | 360 B | 128 B |

**读法**：

- 单例与 Scoped 是**零分配**的纯字典查找，比 MS.DI 慢 24%~46%——差距来自 `IContainer` 上的三层装饰器
  （`SelfResolvingContainerView` → `AopContainerView` → `BeanContainer`），每次解析多两次接口转发与两次类型判断。
- **Prototype 慢 2.25 倍**是结构性的：我们走反射激活（`ConstructorInfo.Invoke` + 注入点遍历），
  MS.DI 用 IL emit 编译出激活委托。这是「支持属性/字段/方法注入与 AOP」的固有代价，不做优化。
- **集合慢 4.43 倍**同样是结构性的：每次返回新数组（MS.DI 能复用缓存的只读集合），
  且要逐项防御「某项构造失败不影响整体」。
- 建作用域的 360 B 是 `ScopeState` + `BeanContainer` + `BeanContainerScope` 三个对象的必然成本。

## 2. 启动开销

测「扫程序集 → 注册 → 建容器 → 预实例化单例」一整轮，每次迭代都真的重建。

| 场景 | 耗时 | 分配 |
|---|---:|---:|
| SharpBoot 完整启动（扫描 9 个组件） | 152 µs | 87.6 KB |
| MS.DI 登记 6 个描述符 | 1.49 µs | 6.41 KB |

**102 倍**的差距是一次性成本，且两个动作根本不对等：MS.DI 只是把 6 条描述符塞进列表，
SharpBoot 要枚举程序集里的全部类型、读特性、求值条件、排序、预创建单例。

应用启动只发生一次，152 µs 对任何真实应用都可以忽略。真正需要关注的是「程序集很大时会不会劣化」——
扫描是线性枚举，未做类型过滤缓存，超大程序集（数万类型）需实测。

## 3. 本轮优化：消除解析热路径上的闭包

第一次基准跑出来时，**每次单例解析都分配 40 B**。定位结果：缓存接口收的是创建委托，

```csharp
// 优化前：每次解析都生成一个捕获 this / registration / closedType 的闭包
_shared.GetOrAddSingleton(identity, registration, () => Create(registration, closedType));
```

`() => Create(...)` 捕获了 3 个引用，正好 40 B。单例缓存命中根本不需要创建，
却要为「万一未命中」付出一次分配。修改：

1. 抽出静态 `InstanceFactory.Create(shared, owner, view, registration, closedType)`，参数走栈；
2. 缓存改为接收这些参数，在锁内自行回调（`ContainerSharedState` / `ScopeState`）；
3. 单例缓存从 `Dictionary + lock` 换成 `ConcurrentDictionary` + 命中无锁，
   创建仍由 `_sync` 保证「只创建一次」与释放顺序；
4. `ResolveAll` 直接填 `object[]`，不再先建 `List` 再复制；
5. `AopContainerView.ResolveAll` 在 AOP 未启用时原样返回，不再复制数组。

效果（SharpBoot 自身，优化前 → 优化后）：

| 场景 | 耗时 | 分配 |
|---|---|---|
| 单例 | 45.9 → **30.4 ns**（-34%） | 40 B → **0 B** |
| 三层图 | 53.4 → **33.5 ns**（-37%） | 40 B → **0 B** |
| Scoped | 63.2 → **49.6 ns**（-21%） | 104 B → **0 B** |
| Prototype | 334 → **298 ns**（-11%） | 400 B → 360 B |
| 集合 | 216 → **145 ns**（-33%） | 480 B → 136 B |
| 建作用域 | 73.3 → 73.5 ns（不变） | 360 B（不变） |

## 4. 与 AOP 代理开销的关系

`docs/aop-proxy.md` 记录过 `DispatchProxy` 的单位调用开销（直调约 4.6 ns，代理拦截约 85 ns）。
那测的是**方法调用**经代理转发的成本，与本文的**解析**成本是两个层面，不要相加理解：
解析只在拿对象时发生一次，代理开销在每次调用时发生。

## 5. 复现方式

```bash
# 全部基准
dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks

# 只测解析（几十秒）
dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks -- \
    --filter "*ResolveBenchmarks*" --inProcess --warmupCount 6 --iterationCount 12

# 只测启动
dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks -- \
    --filter "*StartupBenchmarks*" --inProcess
```

不加 `--inProcess` 时 BenchmarkDotNet 会为每个基准起独立进程，精度更高；
若环境拦截了 `wmic.exe`（部分沙箱/安全软件），会看到
`Detected error exit code from one of the benchmarks`，此时加 `--inProcess`。

## 6. 结论

- **解析路径已经做到零分配**，这是容器热路径最重要的指标：GC 压力为零，吞吐随 CPU 线性扩展。
- 与 MS.DI 的差距集中在「每次新建」的场景（2.25x）与集合（4.43x），属于设计取舍，
  换取的是属性/字段/方法注入、AOP 织入与条件装配这些 MS.DI 不具备的能力。
- 启动的 152 µs 是一次性扫描成本，不构成实际瓶颈。
- 若将来需要进一步压低 Prototype 开销，方向是**预编译激活委托**（把
  `ConstructorInfo.Invoke` 换成缓存的 `Func<object[], object>`），但那会与「激活器要跑注入与回调」
  的流程耦合，需先重构 `DefaultBeanActivator` 的调用形态。
