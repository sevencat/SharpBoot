# DispatchProxy 能力矩阵与实测数据

本文是 `sharpboot-272972.17` 的产出，为 `IProxyFactory` 的实现定边界。
所有数据来自本仓库测试工程（`tests/SharpBoot.Tests/Spike/DispatchProxySpikeTests.cs`），
在 .NET 10.0.15 上实测，不是从资料推断。

## 结论摘要

| 能力 | 结论 | 影响 |
|---|---|---|
| 接口代理 | ✅ 可用 | 这是唯一支持的形态 |
| 类代理 | ❌ 抛 `ArgumentException` | 明确不支持，`IProxyFactory` 需自行判断 |
| 代理类密封 | ❌ 抛 `ArgumentException` | 代理基类必须非 sealed、public |
| 泛型接口闭合为具体类型 | ✅ 可用 | 常见仓储形态可用 |
| 开放泛型接口（`IRepository<>`） | ❌ 抛 `ArgumentException` | 开放泛型不能直接代理，需在解析时闭合 |
| internal 接口 | ✅ 可用（同程序集） | 跨程序集的 internal 接口不适用 |
| object 成员 | ❌ 不拦截 | `ToString`/`Equals`/`GetHashCode` 走代理自身实现 |
| ref/out 参数 | ✅ 正常传递 | 无需特殊处理 |
| 多接口实现的单接口代理 | ✅ 只代理指定接口 | 结果对象不能转成其它接口 |

**性能**：直调约 4.6 ns/次，代理拦截约 84–86 ns/次，**约 19–21 倍**。

这比公开资料常引的「10 倍」更差，原因是每次调用都要分配 `object[]`、
值类型参数装箱、再经一次 `MethodInfo.Invoke` 反射转发。
如果 `IProxyFactory` 用预编译委托替代 `Invoke`，能省掉反射部分，
但数组分配与装箱是结构性的，无法消除。

## 逐项说明

### 接口限定与异常类型

```csharp
DispatchProxy.Create<PlainTarget, RecordingProxy>();
// ArgumentException: The type 'PlainTarget' must be an interface, not a class.
```

注意**不是** `NotSupportedException`（不少资料这么写）。
因此 `IProxyFactory` 不应依赖异常类型做分支，而应在调用前用
`serviceType.IsInterface` 自主判断，失败时给出可读诊断而不是抛异常。

### 代理类的两个硬约束

```csharp
public sealed class SealedProxy : DispatchProxy { ... }
DispatchProxy.Create<IPlain, SealedProxy>();
// ArgumentException: The base type 'SealedProxy' cannot be sealed.
```

代理类必须 **public 且非 sealed**：`Create` 会生成一个继承自它的类型。
这与「必须有无参构造」是同一条链路的要求。

### 泛型接口：闭合可以，开放不行

```csharp
// ✅ 闭合为具体引用类型：正常
DispatchProxy.Create<IRepository<string>, RecordingProxy>();

// ❌ 开放泛型定义：失败
DispatchProxy.Create(typeof(IRepository<>), typeof(RecordingProxy));
// ArgumentException: Array may not be empty. (Parameter 'names')
```

这修正了一个流传较广的说法（dotnet/runtime#94096 常被引用来断言
「泛型约束接口无法代理」）。在 .NET 10 上，**闭合为具体类型没有问题**，
真正不行的只有把开放泛型定义当接口类型。

对框架的含义：`@Bean` 产出的服务类型在注册阶段已闭合，
所以常规场景不受影响；但**开放泛型注册**（`Repository<>`）不能直接套代理，
需要在解析到具体闭合类型时再创建。这条写进 `IProxyFactory` 的实现约束。

### internal 接口

```csharp
var proxy = DispatchProxy.Create<IInternalService, RecordingProxy>();   // ✅
```

.NET 10 上同程序集的 internal 接口可以代理。
但代理类型生成在同一个程序集内，**跨程序集的 internal 接口无法这样用**——
那需要 `InternalsVisibleTo`，不在框架职责内。

### object 成员不被拦截

```csharp
proxy.ToString();      // "generatedProxy_2"
proxy.GetHashCode();   // 走代理自身
proxy.Equals(proxy);
```

`Invoke` 完全没有被触发。切面无法拦截这三个成员，
文档里必须写明，否则用户会困惑「为什么我在 `ToString` 上打的切面没生效」。

### 一次性只代理一个接口

```csharp
var first = DispatchProxy.Create<IFirst, RecordingProxy>();
first.First();                    // ✅ "first"
first is ISecond;                 // ❌ false
```

目标对象即使同时实现 `IFirst` 与 `ISecond`，代理也只暴露指定那一个接口。
因此 `IProxyFactory` 需要按「对外暴露的服务接口」逐个创建代理，
而不是每个实现类型只造一个。

### ref / out 参数

```csharp
proxy.Transform(ref value, out var text);   // ✅ value=20, text="20"
```

正常传递，无需特殊处理。

## 对 `IProxyFactory` 的实现约束

1. **入口先判 `IsInterface`**，非接口直接返回原对象并记一条诊断，不抛异常。
2. **代理基类非 sealed、public**，且提供无参构造；不能按接口逐个手写，用 `Create(Type, Type)` 重载 + 类型缓存。
3. **同一次调用只代理一个接口**：按服务接口分别创建，外部拿到的是各自独立的代理实例。
4. **不要依赖异常类型**区分失败原因，按前置条件自行校验。
5. **`TargetMethod` 需要自行映射**：`Invoke` 拿到的是接口方法，要经 `GetInterfaceMap` 找到实现方法；结果应缓存，否则每次调用都要查。
6. **性能敏感路径考虑预编译委托**：把 `MethodInfo.Invoke` 换成 `Func<object, object[], object>` 缓存，可省掉反射转发（但数组分配与装箱仍在）。
7. **`object` 成员无法拦截**，写进文档。

## 与 NativeAOT 的关系

`RuntimeFeature.IsDynamicCodeSupported` 在当前 JIT 运行时为 `true`，
`DispatchProxy.Create` 依赖 `Reflection.Emit` 生成类型，在 NativeAOT 下会抛
`PlatformNotSupportedException`。

但本框架**不承诺 NativeAOT**（docs/decisions.md §10），因此不在 `IProxyFactory` 里做降级探测：
`NullProxyFactory` 的定位是「用户显式指定时不代理」，不是自动降级开关。
