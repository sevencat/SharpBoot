# SharpBoot

Spring Boot 风格的 .NET IoC 注解框架。目标是把 Spring 的那套注解语义完整带到 .NET：组件扫描、构造/属性/方法注入、配置与占位符、SpEL 表达式、条件装配、生命周期、AOP 切面。

内置容器后端，**零 NuGet 依赖**；`IContainerBackend` 仍对外开放，可自行接入第三方容器。

NuGet：[Sevencat.SharpBoot](https://www.nuget.org/packages/Sevencat.SharpBoot) · [Sevencat.SharpBoot.Host](https://www.nuget.org/packages/Sevencat.SharpBoot.Host)

## 当前状态

核心功能已就绪：扫描与条件装配、四种注入位置、生命周期、AOP 织入、配置绑定、表达式引擎、容器后端规格测试、宿主桥接。
规格测试 **582 项**全绿（含「文档示例可编译」校验）。

解析路径**零分配**：单例 30 ns、作用域内 50 ns（与 MS.DI 同量级，见 [docs/performance.md](docs/performance.md)）。

| 文档 | 内容 |
|---|---|
| **[docs/usage.md](docs/usage.md)** | **每个功能的详细使用说明**（推荐从这里开始） |
| [docs/decisions.md](docs/decisions.md) | 设计决策与取舍理由 |
| [docs/performance.md](docs/performance.md) | 解析与启动开销实测（含与 MS.DI 的对照） |
| [docs/aop-proxy.md](docs/aop-proxy.md) | `DispatchProxy` 的能力矩阵与实测性能 |

任务进度见 `bds list`。

## 交付形态

两个包，按「是否需要宿主」二选一：

| 场景 | 安装 |
|---|---|
| 控制台 / 类库 / 只需要 `.env` | `Sevencat.SharpBoot` |
| Web / Generic Host / 要读 `appsettings.json` | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Host` |

```bash
# 控制台：一个包就够
dotnet add package Sevencat.SharpBoot

# Web / Generic Host（想读 JSON/环境变量/命令行，自行再引对应的 Configuration 包）
dotnet add package Sevencat.SharpBoot
dotnet add package Sevencat.SharpBoot.Host
```

| 包 | NuGet | 内含 |
|---|---|---|
| `Sevencat.SharpBoot` | [nuget.org/packages/Sevencat.SharpBoot](https://www.nuget.org/packages/Sevencat.SharpBoot) | 门面兼引擎 + **内置容器后端** + 配置抽象 + `.env` 解析。零 NuGet 依赖 |
| `Sevencat.SharpBoot.Host` | [nuget.org/packages/Sevencat.SharpBoot.Host](https://www.nuget.org/packages/Sevencat.SharpBoot.Host) | Generic Host / ASP.NET Core 桥接（`IServiceProviderFactory`）+ `IConfiguration` 桥接（`AsSharpBootView()`）+ `AddDotEnv`。只依赖 DI 与 Configuration 的**抽象包** |

- `.env` 不需要宿主包（零依赖解析器在门面里）；要读 `appsettings.json` / 环境变量 / 命令行时，
  由应用自己引用 `Microsoft.Extensions.Configuration.*` 构建 `IConfiguration`，再加 Host 包桥接。
- 宿主包**不提供** `LoadFile` / `FromEnvironment` / `FromCommandLine` 这类来源工厂：配置怎么来由你决定。
- 每个包在 bin 里只产生一个 dll，没有任何被内嵌的第三方程序集。

### 从 0.1.x 升级到 0.2.0

0.2.0 是**破坏性版本**：容器后端由「两个第三方后端」改为「内置实现」，包从 5 个减到 2 个。

| 0.1.x 引用的包 | 0.2.0 改为 |
|---|---|
| `Sevencat.SharpBoot.Autofac` 或 `.DryIoc` | `Sevencat.SharpBoot` |
| `Sevencat.SharpBoot.Autofac.Host` 或 `.DryIoc.Host` | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Host` |

代码侧三处改动：

```csharp
// 1) 删掉 using SharpBoot.Autofac;（或 SharpBoot.DryIoc）
// 2) 删掉 UseBackend 调用——默认就用内置后端
//    若保留也无妨：传 SharpBootContainerBackend 或任何自定义 IContainerBackend 都行
var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)
    .Build();

// 3) [PropertySource] 已删除，改用来源叠加
var config = new CompositeConfigurationView(
[
    new ConfigurationSourceEntry("appsettings.json", 0, jsonView!),
    new ConfigurationSourceEntry(".env", 1, DotEnvConfigurationView.Load(".env")!),
]);
```

`IContainer` / `IContainerBackend` / `IActivationContext` 等 SPI **未变**，自定义后端的实现无需修改。
`SharpBoot.Configuration.Microsoft` 命名空间也未变，只是所在包从门面移到了 `Sevencat.SharpBoot.Host`。

### 从 0.2.0 升级到 0.2.1

- **`Sevencat.SharpBoot.Host` 精简依赖**：删除 `MicrosoftConfigurationSources`（`LoadFile` / `LoadEmbedded` /
  `FromEnvironment` / `FromCommandLine`）。配置源改由应用自己构建 `IConfiguration` 后交给
  `configuration.AsSharpBootView()`；宿主包只依赖 DI 与 Configuration 的抽象包。
- 新增 `builder.AddDotEnv(path)`：把门面自带的 `.env` 解析器接入 `IConfigurationBuilder`。
- 修复 `UseExpressions` 未对 `[Value("#{...}")]` 生效的问题。

## 快速上手

```csharp
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Engine;

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)           // 扫描范围
    .UseConfiguration(InMemoryConfigurationView.Empty)  // 或 configuration.AsSharpBootView()
    .Build();                                           // 立即构建 + 预创建单例（默认用内置后端）

using (app)
{
    var service = app.Resolve<IOrderService>();
    Console.WriteLine(service.Place("A1"));             // ORDER-A1-143012
}

public interface IOrderService { string Place(string id); }

[Service]
public sealed class OrderService(
    [Value("${app.prefix:ORDER}")] string prefix,
    IClock clock) : IOrderService
{
    public string Place(string id) => $"{prefix}-{id}-{clock.Now():HHmmss}";
}

[Component]
public sealed class Clock : IClock { public DateTime Now() => System.DateTime.Now; }

public interface IClock { DateTime Now(); }
```

`Build()` 会扫描 → 注册 → 建容器 → **预创建所有非 `[Lazy]` 单例**，让配置错误在启动期暴露。

### 单组件的执行顺序

每个组件**完整走完**下面七步，才轮到下一个（不是「先全部构造、再全部初始化」）：

```
构造（先递归解析依赖，依赖会完整走完这套流程）
  → 属性/字段/方法注入
  → 所有 BeanPostProcessor.Before（按 [Order] 升序）
  → [PostConstruct]
  → InitMethod
  → 所有 BeanPostProcessor.After（按 [Order] 升序）
  → 就绪（织入 AOP 代理）
```

由此得到两个重要结论：

- **依赖先完成初始化**：`B` 依赖 `A` 时，`A.PostConstruct` 早于 `B.ctor`，
  构造器里拿到的依赖已完全可用。
- **`[Order]` 只决定组件间的尝试顺序**，依赖会插队（见下文）。

完整流程（启动七阶段、多后置处理器、销毁逆序）见 [docs/usage.md §2](docs/usage.md)。

## 生命周期与作用域

这一节是实机验证过的行为，不是推断。容易与 Spring / Autofac 习惯混淆的地方都标了对照。

### 单例默认自动创建（没有 `AutoActivate` 特性）

`Autofac.Annotation` 需要 `[Component(AutoActivate = true)]` 才会在启动时创建实例，因为它默认 transient 懒加载。
本项目**默认就是 Singleton + eager**，因此没有也不需要 `AutoActivate`：

| 想要的效果 | `Autofac.Annotation` | SharpBoot |
|---|---|---|
| 启动即创建 | `AutoActivate = true` | **默认**，无需标注 |
| 首次解析才创建 | 默认行为 | `[Lazy]` |

容器构建完成后立即实例化所有非 `[Lazy]` 单例，让配置错误在启动期暴露；
单个失败记 `SB1019` 并继续，避免一个 Bean 坏掉就看不到其它诊断。

### `[PostConstruct]` 在注入完成后立即执行

顺序已在上面「单组件的执行顺序」写明。补充几点：

- 回调里能访问到已注入的依赖（实测 `dep=dep`，不是 `null`）。
- 因为是 eager，它会在**容器构建阶段**就跑完，而不是等到第一次解析。
- 方法必须无参；允许返回 `void` / `Task` / `ValueTask`，引擎同步等待。
- 一个类只允许一个 `[PostConstruct]` 方法。
- **释放时**执行 `[PreDestroy]` → `DestroyMethod`，且按创建顺序**逆序**。
- 单例在应用关闭时释放；Scoped 在所属作用域释放时执行（根容器也是作用域，随容器释放）。
- 原型不跟踪销毁（与 Spring 一致），`[PreDestroy]` / `DestroyMethod` 不执行；其 `IDisposable` 的释放不属于框架保证的范围。

### 作用域：`IServiceScope` 与容器自身都可注入

`IContainer.CreateScope()` 创建子作用域，对应 Autofac 的 `ILifetimeScope` / Spring 的 `ApplicationContext` 层级能力：

```csharp
using var scope = app.Container.CreateScope();
var bean = scope.Services.Resolve<MyScopedBean>();
```

`IContainer` 与 `IServiceScope` 也能作为依赖注入，用于在 Bean 内部动态解析：

```csharp
[Component]
public sealed class DynamicResolver(IContainer container)
{
    public ITarget ResolveTarget() => container.Resolve<ITarget>();
}
```

- 注入到的是**当前作用域的视图**：`Scoped` 组件拿到自己所在作用域的视图，`Singleton` 拿到根容器视图。
- `IServiceScope` 是**不拥有**作用域的包装：`Dispose` 它不会拆掉真实作用域，
  需要新作用域时请调用 `container.CreateScope()`。
- 应用层 `container.Resolve<IContainer>()` 同样可用。

### Web：每个请求一个组件

用标准的 `AddScoped<T>()`，链路完全走 MS.DI 语义：

```csharp
builder.Host.UseServiceProviderFactory(new SharpBootContainerBuilder());

services.AddScoped<MyDbContext>();     // 每个 HTTP 请求一个实例
services.AddSingleton<ICache, Cache>(); // 全局一个
```

```
AddScoped<T>()  →  ServiceLifetime.Scoped  →  BeanLifetime.Scoped
                →  每个请求由 IServiceScopeFactory 建 IServiceScope
                →  HttpContext.RequestServices 即该作用域
```

子作用域行为已实测且行为一致：**同作用域内同一实例、跨作用域不同实例**，作用域释放时回收其托管的可释放对象。

### 从根容器解析 Scoped 得到应用级实例

**根容器本身就是一个作用域**，行为一致：从根容器解析 Scoped 得到的是
「应用生命周期内唯一」的一份，容器释放时一起销毁。

```csharp
app.Container.Resolve<ScopedBean>();      // 应用级唯一实例（根作用域）

using var scope = app.Container.CreateScope();
scope.Services.Resolve<ScopedBean>();     // 每个作用域一份
```

为什么这样定：

- **注意副作用**：单例里注入的 Scoped 依赖会拿到根作用域那一份，生命周期被延长到整个应用。
  如果那是 `DbContext` 之类的每请求状态，请改为注入 `IContainer`（`IServiceScopeFactory`）
  按需开作用域，而不是把 Scoped 直接塞进单例。

### `[Order]` 决定创建顺序，但依赖优先

`[Order]` 值**小者先创建**，行为一致。排序键依次为：`Order` → 程序集名 → `MetadataToken`，
因此未标注的组件保持**源码声明顺序**。

```csharp
[Component] [Order(1)]  public sealed class Early { }     // 先
[Component] [Order(10)] public sealed class Late { }      // 后
```

实测顺序 `Unordered(0) → Early(1) → Late(10)`。

**但它只决定「尝试顺序」**：被依赖者一定先创建，即使它的 `[Order]` 更大。

```csharp
[Component] [Order(1)]  public sealed class Small(Big big) { }
[Component] [Order(99)] public sealed class Big { }
// 实际顺序：Big(99) → Small(1)
```

要表达「B 必须等 A 完全就绪」用 `[DependsOn]`（只影响顺序，不注入）；
真正需要 A 的实例就用构造器注入。详见 [docs/usage.md](docs/usage.md) 的 §10。

## 已知限制清单

这些是当前刻意未做或行为受限的地方，避免踩坑（`§` 指 [docs/decisions.md](docs/decisions.md) 的章节）：

| 限制 | 现状 | 说明 |
|---|---|---|
| 单例依赖 Scoped | 单例拿到根作用域的那一份，生命周期被延长到应用结束 | 与 Spring 容器语义一致，见 §5.6 |
| 从根容器解析 Scoped | 得到应用级唯一实例（根容器即作用域） | 见 §5.6 |
| `[Autowired]` 集合注入只支持 `IEnumerable<T>` | 多实现注入请声明 `IEnumerable<T>`；`List<T>`/`IList<T>` 不支持。**字典映射** `IReadOnlyDictionary<string,T>` 支持（注意与 `[Value]` 的集合绑定区分开） | 设计如此，见 §5.5 |
| 循环依赖 | 构造器环与属性环都直接报错（`CircularDependencyException`，消息含完整链路） | 设计如此，见 §5.3 |
| 类代理 / 开放泛型代理 | 只支持闭合接口代理 | 设计如此，见 §7.1 |
| NativeAOT / 裁剪 | 不支持 | 设计如此，见 §10 |
| DI 注册的类型没有属性注入 | `AddScoped<T>()` 等只有构造器注入；`[Component]` 扫描才有完整能力 | 设计如此，见 §1.3 |
| 配置键写法 | 大小写、`:`/`.`/`__` 层级分隔、`-`/`_` 单词分隔都互认（`retry-count` ≡ `RetryCount`）；环境变量层只做标准转换 | 设计如此，见 §6.1.1 |
| 占位符里的 `:` | 是默认值分隔符（`${key:default}`），路径要用点号；把路径写成冒号会被明确报错并提示正确写法 | 设计如此，见 §6.2.1 |
| 原型 | 不执行 `[PreDestroy]`，也不由容器释放 `IDisposable`——与 Spring 一致，容器不跟踪 prototype 的销毁 | 设计如此，见 §4.8.3 |
| 第三方容器 | 不支持开箱接入；`IContainerBackend` 对外开放，可自行实现 | 设计如此，见 §1.1 |

## 关键设计决定

完整清单见 [docs/decisions.md](docs/decisions.md)，其中几条最容易被误判：

- **默认生命周期是 Singleton（eager）**，对齐 Spring，而不是 `Autofac.Annotation` 的 Transient 懒加载。
- **只支持接口代理**，基于 BCL 的 `DispatchProxy`，不引入 Castle。因此切面只能作用于有接口的服务。
- **表达式自研**，实现 `#{}` 与 `${}`；不依赖已停止维护的 `Spring.EL`。
- **目标框架 `net8.0` + `net10.0`**，共用代码锁 C# 12。
- **不支持循环依赖**，属性环与构造器环都直接报错。`Lazy<T>` / `ObjectFactory<T>` 只能推迟**首次解析**，
  不能打破构造器环（容器在激活前就检测到环），正确做法是重构依赖方向或改为按需从容器获取。
- **不支持 NativeAOT / 裁剪**：扫描与反射装配跟裁剪本质对立，需要 AOT 请用别的 DI 方案。
- **配置桥接放在宿主包里，且只依赖抽象包**：`IConfiguration` → `IConfigurationView` 的桥接与
  `AddDotEnv` 编入 `SharpBoot.Host.dll`，宿主包只依赖 `Configuration.Abstractions` 与
  `DependencyInjection.Abstractions`；JSON / 环境变量 / 命令行等配置源由应用自己构建后传入。
  门面保持零 NuGet 依赖，控制台不被拖入 DI 与配置生态。`.env` 由门面自带的零依赖解析器处理
  （`DotEnvConfigurationView`）。
- **`[Value]` 不只支持标量**：整串单个 `${key}` 且目标类型无法由字符串构造时，按配置节绑定，
  因此实体、`IList<T>`/`IReadOnlyList<T>`、`IDictionary<string,V>`/`IReadOnlyDictionary<string,V>` 都能注入。

## 构建

```bash
dotnet build SharpBoot.sln
dotnet test SharpBoot.sln
```

没有额外工具步骤：内置后端直接用 C# 实现，不需要 ILRepack 之类的合并工具。

打包：

```bash
dotnet pack SharpBoot.sln -c Release -o artifacts
```

产物只有两个包，每个包每 TFM 一个 dll，不附带任何第三方容器程序集。

性能基准：

```bash
dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks -- --filter "*ResolveBenchmarks*"
```

结果解读见 [docs/performance.md](docs/performance.md)。

## 许可

MIT
