# SharpBoot

Spring Boot 风格的 .NET IoC 注解框架。目标是把 Spring 的那套注解语义完整带到 .NET：组件扫描、构造/属性/方法注入、配置与占位符、SpEL 表达式、条件装配、生命周期、AOP 切面，并且**容器后端可替换**。

后端已实现两个：Autofac 与 DryIoc，共用同一套引擎与规格测试。

## 当前状态

核心功能已就绪：扫描与条件装配、四种注入位置、生命周期、AOP 织入、配置绑定、表达式引擎、双后端一致性、宿主桥接。
规格测试 **632 项**全绿（含双后端一致性套件与「文档示例可编译」校验）。

| 文档 | 内容 |
|---|---|
| **[docs/usage.md](docs/usage.md)** | **每个功能的详细使用说明**（推荐从这里开始） |
| [docs/decisions.md](docs/decisions.md) | 设计决策与取舍理由 |
| [docs/aop-proxy.md](docs/aop-proxy.md) | `DispatchProxy` 的能力矩阵与实测性能 |

任务进度见 `bds list`。

## 交付形态

五个包里，普通项目装两个，Web 项目把第二个换成 Host 版：

| 场景 | 安装这两个即可 |
|---|---|
| 控制台 / 类库 | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Autofac`（或 `.DryIoc`） |
| Web / 宿主 | `Sevencat.SharpBoot` + `Sevencat.SharpBoot.Autofac.Host`（或 `.DryIoc.Host`） |

```bash
# 控制台
dotnet add package Sevencat.SharpBoot
dotnet add package Sevencat.SharpBoot.Autofac

# Web / Generic Host（换成 DryIoc 版本同理）
dotnet add package Sevencat.SharpBoot
dotnet add package Sevencat.SharpBoot.Autofac.Host
```

| 包 | 内含 |
|---|---|
| `Sevencat.SharpBoot` | 门面兼引擎：注解、容器无关 SPI、SpEL 表达式引擎、装配编排、`.env` 解析，以及 `Microsoft.Extensions.Configuration` 适配层（`AsSharpBootView`、`AddMicrosoftSources`） |
| `Sevencat.SharpBoot.Autofac` | Autofac 后端，`Autofac.dll` 以 ILRepack 内部化内嵌 |
| `Sevencat.SharpBoot.DryIoc` | DryIoc 后端，DryIoc 以**源码**内嵌（public 类型已为 internal） |
| `Sevencat.SharpBoot.Autofac.Host` | Autofac 后端 + Generic Host / ASP.NET Core 桥接，单 dll |
| `Sevencat.SharpBoot.DryIoc.Host` | DryIoc 后端 + Generic Host / ASP.NET Core 桥接，单 dll |

**后端包互斥**：上述四个后端/宿主包各自包含容器后端类型，**同一项目只能引用其中一个**。
需要对照测试两个后端时，请拆成两个项目。

**每个包在 bin 里只产生一个 dll**（外加门面 `SharpBoot.dll`），
容器与配置依赖不会留下额外文件。

## 快速上手

```csharp
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Autofac;
using SharpBoot.Configuration;
using SharpBoot.Engine;

var app = new SharpBootBuilder()
    .ScanAssemblies(typeof(Program).Assembly)           // 扫描范围
    .UseConfiguration(InMemoryConfigurationView.Empty)  // 或 configuration.AsSharpBootView()
    .UseBackend(a => new AutofacContainerBackend(a))    // 容器后端
    .Build();                                           // 立即构建 + 预创建单例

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
- ⚠ `[PreDestroy]` / `DestroyMethod` 目前**只对单例生效**，Scoped 与原型不调用
  （它们的 `IDisposable.Dispose` 仍会执行）。见文末限制清单。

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
builder.Host.UseServiceProviderFactory(
    new SharpBootContainerBuilder()
        .UseBackend(activator => new AutofacContainerBackend(activator)));

services.AddScoped<MyDbContext>();     // 每个 HTTP 请求一个实例
services.AddSingleton<ICache, Cache>(); // 全局一个
```

```
AddScoped<T>()  →  ServiceLifetime.Scoped  →  BeanLifetime.Scoped
                →  每个请求由 IServiceScopeFactory 建 IServiceScope
                →  HttpContext.RequestServices 即该作用域
```

子作用域行为已实测且两后端一致：**同作用域内同一实例、跨作用域不同实例**，作用域释放时回收其托管的可释放对象。

### 从根容器解析 Scoped 会明确失败

两个后端已统一：**从根容器解析 Scoped 一律抛 `InjectionException`**，消息提示改用 `IServiceScope`。

```csharp
app.Container.Resolve<ScopedBean>();      // ✗ 抛异常

using var scope = app.Container.CreateScope();
scope.Services.Resolve<ScopedBean>();     // ✓
```

为什么这样做：

- Autofac 默认把根容器也当作用域，`Resolve<ScopedBean>()` 会**静默成功**并返回一个永久实例。
  这正是「scoped 被单例捕获」的经典来源——单例里注入 Scoped 依赖不报错，而是让 DbContext 被所有请求共用。
- DryIoc 原本就抛 `NoCurrentScope`，但它的 `ResolveOptional` 会**静默返回 null**，
  注入路径正是走 `ResolveOptional`，于是退化成「注入 null」。
- 因此引擎在两个后端的 `Resolve` / `ResolveOptional` **与激活上下文**里都做了前置拦截，
  保证四条路径给出同一条可操作的消息。

**副作用（刻意的）**：单例不能依赖 Scoped 组件，构建/解析时会直接报错。
需要「单例用到 Scoped」时应改为依赖 `IServiceScopeFactory`（`IContainer`）按需开作用域。

### `[Order]` 决定创建顺序，但依赖优先

`[Order]` 值**小者先创建**，两个后端一致。排序键依次为：`Order` → 程序集名 → `MetadataToken`，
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
| 单例不能依赖 Scoped | 构建或解析时抛 `InjectionException`，防止生命周期被错误延长 | 设计如此，见 §5.6 |
| 从根容器解析 Scoped | 抛 `InjectionException`，两个后端一致 | 设计如此，见 §5.6 |
| `[Autowired]` 集合注入只支持 `IEnumerable<T>` | 多实现注入请声明 `IEnumerable<T>`；`List<T>`/`IList<T>` 不支持。**字典映射** `IReadOnlyDictionary<string,T>` 支持（注意与 `[Value]` 的集合绑定区分开） | 设计如此，见 §5.5 |
| 循环依赖 | 构造器环与属性环都直接报错（`CircularDependencyException`，消息含完整链路） | 设计如此，见 §5.3 |
| 类代理 / 开放泛型代理 | 只支持闭合接口代理 | 设计如此，见 §7.1 |
| NativeAOT / 裁剪 | 不支持 | 设计如此，见 §10 |
| DI 注册的类型没有属性注入 | `AddScoped<T>()` 等只有构造器注入；`[Component]` 扫描才有完整能力 | 设计如此，见 §1.3 |
| 配置键写法 | 大小写、`:`/`.`/`__` 层级分隔、`-`/`_` 单词分隔都互认（`retry-count` ≡ `RetryCount`）；环境变量层只做标准转换 | 设计如此，见 §6.1.1 |
| Scoped / 原型的销毁回调 | `[PreDestroy]` / `DestroyMethod` **只对单例执行**；`IDisposable.Dispose` 仍会调用 | 待修差异，见 §4.8.3 |
| 四个后端/宿主包互斥 | 同一项目只能引用一个 | 设计如此，见 §1 |

## 关键设计决定

完整清单见 [docs/decisions.md](docs/decisions.md)，其中几条最容易被误判：

- **默认生命周期是 Singleton（eager）**，对齐 Spring，而不是 `Autofac.Annotation` 的 Transient 懒加载。
- **只支持接口代理**，基于 BCL 的 `DispatchProxy`，不引入 Castle。因此切面只能作用于有接口的服务。
- **表达式自研**，实现 `#{}` 与 `${}`；不依赖已停止维护的 `Spring.EL`。
- **目标框架 `net8.0` + `net10.0`**，共用代码锁 C# 12。
- **不支持循环依赖**，属性环与构造器环都直接报错。`Lazy<T>` / `ObjectFactory<T>` 只能推迟**首次解析**，
  不能打破构造器环（容器在激活前就检测到环），正确做法是重构依赖方向或改为按需从容器获取。
- **不支持 NativeAOT / 裁剪**：扫描与反射装配跟裁剪本质对立，需要 AOT 请用别的 DI 方案。
- **配置适配层放在门面里**：`IConfiguration` ↔ `IConfigurationView` 的桥接编入 `SharpBoot.dll`，
  因此门面依赖 `Microsoft.Extensions.Configuration.*`。这是为了四个后端/宿主包不重复内嵌同一批类型。
  `.env` 文件由门面自带的零依赖解析器处理（`DotEnvConfigurationView`）。
- **`[Value]` 不只支持标量**：整串单个 `${key}` 且目标类型无法由字符串构造时，按配置节绑定，
  因此实体、`IList<T>`/`IReadOnlyList<T>`、`IDictionary<string,V>`/`IReadOnlyDictionary<string,V>` 都能注入。

## 构建

```bash
dotnet tool restore        # 首次：还原 ilrepack（用于内嵌容器）
dotnet build SharpBoot.sln
dotnet test SharpBoot.sln
```

`SharpBoot.Autofac` 在每次构建结束后把 `Autofac.dll` 内嵌进自身并 `internalize`，
因此输出目录里只有一个 `SharpBoot.Autofac.dll`。跳过 `dotnet tool restore` 会在这里报错。

打包会额外验证产物里没有独立的容器程序集：

```bash
dotnet pack SharpBoot.sln -c Release -o artifacts
```

## 许可

MIT
