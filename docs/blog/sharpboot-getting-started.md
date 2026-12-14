# SharpBoot：在 .NET 里写 Spring Boot 风格的注解

如果你写过 Java，看到下面这段代码应该很眼熟：

```java
@Service
public class OrderService {
    @Autowired private PaymentGateway gateway;

    @Value("${app.prefix:ORDER}") private String prefix;

    public String place(String id) {
        return prefix + "-" + id;
    }
}
```

SharpBoot 就是让这段代码在 .NET 里几乎一字不改地跑起来——`@Service` 改成 `[Service]`，`@Autowired` 改成 `[Autowired]`，其余思路完全一致。

它主要参照 **Spring Boot**：注解命名、条件装配、`@Configuration`/`@Bean` 的写法，以及「默认 Singleton + eager 预实例化」的语义，都尽量对齐。

同时也致敬 **[yuzd/Autofac.Annotation](https://github.com/yuzd/Autofac.Annotation)**。在 .NET 生态里把 Spring 那套注解搬到 C# 这件事，yuzd 早就做成了一套完整可用的实现，很多人（包括我）是看了它才意识到「原来 .NET 也能这么写」。

这篇文章只讲怎么用。

## 装什么

```bash
# 控制台 / 类库：一个包，零依赖
dotnet add package Sevencat.SharpBoot

# Web / Generic Host：再加宿主包
dotnet add package Sevencat.SharpBoot.Host
```

第一个包自带容器实现，没有任何 NuGet 依赖。第二个包引入 `Microsoft.Extensions.DependencyInjection.Abstractions` 与 `Microsoft.Extensions.Configuration.Abstractions`：用于 Generic Host 桥接、`IConfiguration` 桥接，外加把 `.env` 接进 `IConfigurationBuilder`。JSON、环境变量、命令行这些配置源由你自己引用并构建好 `IConfiguration` 传进来（需要时再自己装 `Microsoft.Extensions.Configuration.Json` 等包）。

## 三步跑起来

**1. 声明组件**——`[Component]` 是根注解，`[Service]`/`[Repository]`/`[Controller]` 只是可读性别名，语义完全相同。

```csharp
public interface IOrderService { string Place(string id); }

[Service]
public sealed class OrderService : IOrderService
{
    public string Place(string id) => $"ORDER-{id}";
}
```

**2. 指定扫描范围并构建**：

```csharp
using SharpBoot.Attributes;
using SharpBoot.Engine;

using var app = new SharpBootBuilder()
    .ScanTypes(typeof(Program))   // 从这个类型所在的程序集开始扫
    .Build();                     // 构建 + 预创建所有单例

Console.WriteLine(app.Resolve<IOrderService>().Place("A1"));   // ORDER-A1
```

**3. 完事。** 没有 `services.AddScoped<...>()` 一长串注册，没有 `BuildServiceProvider()`。

`ScanTypes` 给一个「锚点类型」，框架从它所在的程序集扫。也可以用 `ScanAssemblies(typeof(Program).Assembly)`，或 `Scan(assembly, "MyApp.Services")` 限定命名空间前缀。

框架**只扫你显式指定的程序集**，不会去加载输出目录下的全部 DLL——插件化部署时这点很重要，但也意味着 `ScanTypes` 这行不能省。

## 注解速查

从 Spring 过来的人，直接对号入座：

| 用途 | Spring Boot | SharpBoot |
|---|---|---|
| 声明组件 | `@Component` / `@Service` / `@Repository` / `@Controller` | `[Component]` / `[Service]` / `[Repository]` / `[Controller]` / `[RestController]` |
| 构造/属性/方法注入 | `@Autowired` | `[Autowired]` / `[Inject]` / `[Resource]` |
| 按名注入 | `@Qualifier("x")` | `[Qualifier("x")]` / `[Named("x")]` |
| 首选实现 | `@Primary` | `[Primary]` |
| 注入配置值 | `@Value("${k}")` | `[Value("${k:默认值}")]` |
| 强类型配置 | `@ConfigurationProperties` | `[ConfigurationProperties("prefix")]` |
| 配置类 + Bean | `@Configuration` + `@Bean` | 同左 |
| 初始化/销毁 | `@PostConstruct` / `@PreDestroy` | 同左 |
| 作用域 | `@Scope("prototype")` | `[Scope(BeanLifetime.Prototype)]` |
| 条件装配 | `@ConditionalOnProperty` 等 | 同左 |
| 环境 | `@Profile("dev")` | `[Profile("dev")]` |
| 切面 | `@Aspect` / `@Around` | `[Aspect]` / `[Around]` / `[Pointcut]` |
| 懒加载 | `@Lazy` | `[Lazy]` |
| 启动顺序 | `@Order` / `@DependsOn` | 同左 |

## 注入的四个位置

Spring 能注入的地方，这里都能：

```csharp
[Service]
public sealed class ReportService
{
    private readonly IClock _clock;              // ① 构造器
    private ICache _cache = null!;

    public ReportService(IClock clock) => _clock = clock;

    [Autowired] public IStorage Storage { get; set; } = null!;   // ② 属性

    [Autowired] private ILogger _logger = null!;                 // ③ 字段（可非公开）

    [Autowired]                                     // ④ 方法
    public void Initialize(ICache cache) => _cache = cache;
}
```

构造器注入不写 `[Autowired]` 也行——只有一个公开构造器时自动选它；有多个时用 `[Autowired]` 指定唯一候选，多个都标会直接在注册期报错。

**属性环、字段环一律报错**，不玩「半成品实例」。`Lazy<T>` 只能推迟首次解析，破不了构造器环，正确做法是重构依赖方向。

## 多实现怎么选

同一个接口多个实现，用名称区分：

```csharp
public interface IPaymentGateway { string Id { get; } }

[Service("alipay")]  public sealed class AlipayGateway  : IPaymentGateway { public string Id => "alipay"; }
[Service("wechat")]  public sealed class WechatGateway   : IPaymentGateway { public string Id => "wechat"; }

[Primary] [Service] public sealed class DefaultGateway   : IPaymentGateway { public string Id => "default"; }
```

**按名取**：

```csharp
[Service]
public sealed class Checkout
{
    public Checkout([Qualifier("alipay")] IPaymentGateway gateway) => Gateway = gateway;

    public IPaymentGateway Gateway { get; }
}
```

**按类型取**：有 `[Primary]` 时拿它；没有 `[Primary]` 且多候选时**直接报歧义**，不会静默挑一个。

**全都要**——注入 `IEnumerable<T>`，顺序即注册顺序：

```csharp
[Service]
public sealed class Pipeline(IEnumerable<IPaymentGateway> gateways)
{
    public IReadOnlyList<IPaymentGateway> All { get; } = [.. gateways];
}
```

**要名字的映射**，对应 Spring 的 `Map<String, T>`：

```csharp
[Service]
public sealed class Router(IReadOnlyDictionary<string, IPaymentGateway> gateways)
{
    public string Route(string name) => gateways[name].Id;
}
```

> 集合只支持 `IEnumerable<T>`，`List<T>`/`IList<T>` 不行。字典支持 `IReadOnlyDictionary<string,T>` / `IDictionary<string,T>` / `Dictionary<string,T>`。

## 配置

### `[Value]`：单个值

```csharp
[Service]
public sealed class AppSettings
{
    [Value("${app.name}")]           public string Name { get; set; } = "";
    [Value("${app.port:8080}")]      public int Port { get; set; }              // 带默认值
    [Value("${app.debug:false}")]    public bool Debug { get; set; }            // 自动转 bool
    [Value("${app.net.ports}")]      public List<int> Ports { get; set; } = []; // 集合
    [Value("${app.endpoint}/api")]   public string Endpoint { get; set; } = ""; // 拼接
    [Value("#{2 + 3}")]              public int Sum { get; set; }               // 表达式
}
```

集合支持三种写法，效果等价：逗号分隔 `"1,2,3"`、JSON 数组 `["a","b"]`、按下标组织 `{"0":"a","1":"b"}`。

> `#{}` 表达式需要显式启用引擎，它同时也是 `[ConditionalOnExpression]` 的求值器：
>
> ```csharp
> using SharpBoot.Expressions;
>
> using var app = new SharpBootBuilder()
>     .ScanTypes(typeof(Program))
>     .UseConfiguration(config)
>     .UseExpressions(new DefaultExpressionEngine())   // 启用 #{}
>     .Build();
> ```

### `[ConfigurationProperties]`：整段配置绑类型

```csharp
[ConfigurationProperties("storage")]
public sealed class StorageOptions
{
    public string Root { get; set; } = "";
    public int RetryCount { get; set; } = 3;      // 对应 storage:retryCount / retry-count / RETRY_COUNT
}
```

键匹配是宽松的：大小写不敏感，`:` `.` `__` 三种分隔符等价，`retry-count` / `retryCount` / `retry_count` 指向同一项。层级分隔符 `:` 不会被忽略——`app.name` 和 `appname` 是两个不同的键。

想在字段缺失时启动失败，用 `ConfigurationValidateOnStart`；想严格禁止未知键，关掉 `IgnoreUnknownFields`。

### 配置从哪来

三种来源，按需要选：

```csharp
// ① 内存字典（测试最常用）
var config = new InMemoryConfigurationView(new Dictionary<string, string?>
{
    ["app:name"] = "demo",
    ["app:port"] = "8080",
});

// ② .env 文件（门面自带，零依赖）
var config = DotEnvConfigurationView.Load(".env")!;

// ③ Microsoft.Extensions.Configuration（需要 Sevencat.SharpBoot.Host）
//    配置源包（.Json / .EnvironmentVariables / .CommandLine）由应用自己引用、自己构建
var config = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build()
    .AsSharpBootView();
```

`Sevencat.SharpBoot.Host` 只接受一个构建好的 `IConfiguration`：它只依赖
`Microsoft.Extensions.Configuration.Abstractions` 与 `Microsoft.Extensions.DependencyInjection.Abstractions`，
不负责读 JSON、环境变量或命令行。它额外做的一件事是把门面的 `.env` 解析器接进 `IConfigurationBuilder`：

```csharp
var configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .AddDotEnv(".env")              // 可选：APP_NAME 等价于 app:name
    .Build();

var app = new SharpBootBuilder()
    .ScanTypes(typeof(Program))
    .UseConfiguration(configuration.AsSharpBootView())
    .Build();
```

不想混进 `IConfiguration` 时，用 `CompositeConfigurationView` 把多个视图叠起来，后者覆盖前者：

```csharp
var config = new CompositeConfigurationView(
[
    new ConfigurationSourceEntry("appsettings.json", 0, configuration.AsSharpBootView()),
    new ConfigurationSourceEntry(".env", 1, DotEnvConfigurationView.Load(".env")!),
]);
```

`.env` 的写法很宽松：

```env
# 注释
APP_NAME=booking
APP_PORT=8080
export MODE=prod
QUOTED="say \"hi\""
FULL_URL=${APP_NAME}/v1
```

`APP_NAME=booking` 能被 `${app.name}` 命中——`.env` 的全大写加下划线风格会自动转成层级键。

### 环境变量

`[Value]` 默认在配置源取不到时回退到环境变量（`app.port` → `APP_PORT`）。三种模式可切：

```csharp
[Value("${app.port}", EnvironmentVariableMode = EnvironmentVariableMode.Override)]
public int Port { get; set; }
```

`Never` 只读配置源，`Fallback` 是默认，`Override` 优先环境变量。

## 条件装配

Spring 那套 `@ConditionalOnXxx` 基本都有了，条件在**注册阶段按顺序即时求值**：

```csharp
[Service]
[ConditionalOnProperty("cache:enabled", HavingValue = "true")]
public sealed class RedisCache : ICache { }

[Service]
[ConditionalOnMissingBean(Types = [typeof(ICache)])]     // 没人提供 ICache 时兜底
public sealed class NullCache : ICache { }

[Service]
[ConditionalOnClass(TypeNames = ["StackExchange.Redis.ConnectionMultiplexer"])]  // 类型可加载
public sealed class RedisWarmup { }

[Service]
[ConditionalOnBean(Types = [typeof(ICache), typeof(IMetrics)])]
public sealed class CacheReporter { }

[Service]
[ConditionalOnSingleCandidate(typeof(ICache))]
public sealed class CacheAdmin { }

[Service]
[ConditionalOnExpression("#{'${app.tier}' == 'pro'}")]
public sealed class ProFeature { }
```

注意 `Types` / `TypeNames` 是**命名属性**而不是构造参数：`[ConditionalOnMissingBean(Types = [typeof(ICache)])]`，写成 `[ConditionalOnMissingBean(typeof(ICache))]` 编译不过。`ConditionalOnProperty` 与 `ConditionalOnSingleCandidate` 才有构造参数。

`[Profile]` 控制整组组件是否启用：

```csharp
[Service] [Profile("dev")]  public sealed class FakeMailSender : IMailSender { }
[Service] [Profile("prod")] public sealed class SmtpMailSender : IMailSender { }
```

```csharp
new SharpBootBuilder()
    .ScanTypes(typeof(Program))
    .UseProfiles("prod")
    .Build();
```

条件不满足不会静默消失——开启 `CollectReport()` 后能在报告里看到每一项被跳过及原因。

## 生命周期

| 生命周期 | 行为 |
|---|---|
| `Singleton`（默认） | 容器内唯一，**构建完成后立即创建**（eager） |
| `Scoped` | 每个作用域一份 |
| `Prototype` | 每次解析新建，容器不缓存也不释放 |

```csharp
[Service]                                     // 默认 Singleton
public sealed class Registry { }

[Service] [Scope(BeanLifetime.Scoped)]
public sealed class RequestContext { }

[Service] [Scope(BeanLifetime.Prototype)]
public sealed class Command { }

[Service] [Lazy]                              // 仍是 Singleton，只是跳过 eager
public sealed class HeavyWarmup { }
```

作用域用法：

```csharp
using var scope = app.Container.CreateScope();
var first  = scope.Services.Resolve<RequestContext>();
var second = scope.Services.Resolve<RequestContext>();
// ReferenceEquals(first, second) == true，跨作用域则不同
```

**根容器本身就是一个作用域**——从 `app.Container` 直接解析 `Scoped` 组件得到「应用级唯一」的一份，不报错。这跟 Spring 的 `ApplicationContext` 语义一致。副作用要记住：单例里注入 Scoped 依赖，拿到的是根作用域那份，生命周期被延长到应用结束。

### 回调

```csharp
[Service]
public sealed class ConnectionPool : IDisposable
{
    [PostConstruct]
    public void Warmup() { /* 构造 + 注入之后执行 */ }

    [PreDestroy]
    public void Close() { /* 容器释放时执行 */ }

    public void Dispose() { /* 在 [PreDestroy] 之后 */ }
}
```

执行顺序：`构造 → 注入 → [PostConstruct] → InitMethod`；销毁时 `[PreDestroy] → DestroyMethod → Dispose`，都是**逆序**（后创建的先销毁）。

不想用注解也可以写在特性上：

```csharp
[Service(InitMethod = nameof(Start), DestroyMethod = nameof(Stop))]
public sealed class Worker { public void Start(){} public void Stop(){} }
```

## AOP

只支持**接口代理**，基于 BCL 的 `DispatchProxy`，不额外引入代理库。所以切面作用于「通过接口解析」的调用。

```csharp
public interface IOrderService
{
    string Place(string id);
}

[Service("orderService")]
public sealed class OrderService : IOrderService
{
    public string Place(string id) => $"ORDER-{id}";
}

[Aspect(Order = 0)]
public sealed class LoggingAspect
{
    [Pointcut("execution(* OrderService.*(..))")]     // 切入点声明
    public void Watch() { }

    [Around]
    public async Task<object?> Log(IAspectInvocation invocation, Func<Task<object?>> proceed)
    {
        Console.WriteLine($"→ {invocation.Method.Name}");
        try
        {
            var result = await proceed();
            Console.WriteLine($"← {invocation.Method.Name}");
            return result;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"✗ {invocation.Method.Name}: {ex.Message}");
            throw;
        }
    }
}
```

支持的通知：`[Before]`、`[After]`（等价 finally）、`[AfterReturning]`（正常返回才执行）、`[AfterThrowing(ExceptionType = typeof(...))]`、`[Around]`。

切入点表达式是 AspectJ 子集：`execution` / `within` / `@annotation` / `@within` / `@target` / `args` / `bean`，支持 `&&` `||` `!` 与括号，通配符 `*` `..` `+`。

不需要切面的地方直接排除：

```csharp
[IgnoreAop]                                                  // 类级：排除全部切面
public sealed class HotPathService { }

[IgnoreAop(Targets = [typeof(LoggingAspect)])]                // 只排除指定切面
public sealed class NoLogging { }
```

> 目标类型没有接口时，切面不生效并产生 `SB1002` 诊断，不会静默降级。

## 配置类与 `[Bean]`

手工 new 的对象想交给容器管，用 Spring 的 `@Configuration` + `@Bean` 写法：

```csharp
[Configuration]
public sealed class DataSourceConfiguration
{
    [Bean]
    public IDbConnection CreateConnection([Value("${db.conn}")] string conn)
        => new SqlConnection(conn);

    [Bean("secondary")]
    public IDbConnection CreateSecondary([Value("${db.conn2}")] string conn)
        => new SqlConnection(conn);
}
```

方法参数自动从容器解析（或按 `[Value]` 取配置），返回值按方法返回类型注册。

`[Bean]` 也支持条件和生命周期：

```csharp
[Bean]
[ConditionalOnMissingBean(Types = [typeof(ICache)])]
[Scope(BeanLifetime.Prototype)]
public ICache CreateCache() => new MemoryCache();
```

> 配置类内部直接调用 `this.CreateCache()` 会得到**新实例**，不会走容器。需要复用请从容器解析，或把依赖改成参数注入。

## 在 ASP.NET Core / Generic Host 里用

把宿主默认容器换成 SharpBoot：

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Host.UseServiceProviderFactory(
    new SharpBootContainerBuilder()
        .Configure(engine => engine
            .ScanAssemblies(typeof(Program).Assembly)
            .UseConfiguration(builder.Configuration.AsSharpBootView())));

builder.Services.AddSingleton<IClock, SystemClock>();   // 普通 MS.DI 注册照常可用

var app = builder.Build();
app.MapGet("/", (GreetingService greeting) => greeting.Hello());   // 注解组件与 DI 服务混用
app.Run();
```

`AddScoped<T>()` 映射成 `Scoped`，每请求一份；`AddSingleton` 映射成 `Singleton`。

反过来，已有 `IServiceCollection` 想并入 SharpBoot 容器（控制台/测试常用）：

```csharp
var services = new ServiceCollection();
services.AddSingleton<ILegacyClock, LegacyClock>();

using var app = new SharpBootBuilder()
    .ImportServiceCollection(services)
    .Build();
```

导入的注册只有构造器注入——属性注入、`[PostConstruct]`、AOP 都不适用于它们，因为这些类型没有扫描期元数据。需要完整能力就把类型改成 `[Component]` 走扫描。

## 已知限制

写在明处，省得你踩了才发现：

| 限制 | 说明 |
|---|---|
| 循环依赖 | 构造器环与属性环都直接抛 `CircularDependencyException`，含完整链路 |
| 类代理 | 不支持。切面只对通过接口解析的调用生效 |
| `List<T>` 注入 | 只支持 `IEnumerable<T>`；字典映射支持 |
| NativeAOT / 裁剪 | 不支持。扫描与反射装配跟裁剪本质对立 |
| 全目录扫描 | 不支持，必须显式指定程序集或 `[ComponentScan]` |
| 开放泛型组件 | 只做构造器注入，属性注入与 AOP 不生效（诊断 `SB1070`） |
| 默认生命周期 | Singleton。有状态的服务记得标 `[Scope(BeanLifetime.Prototype)]` |

诊断信息走 `ISharpBootDiagnostics`，也可以开启报告看全貌：

```csharp
using var app = new SharpBootBuilder()
    .ScanTypes(typeof(Program))
    .CollectReport()
    .Build();

Console.WriteLine(app.Report?.ToText());     // 注册了什么、跳过了什么、为什么
foreach (var d in app.Diagnostics)
    Console.WriteLine($"{d.Level} {d.Code}: {d.Message}");
```

---

源码、完整文档与性能数据：https://github.com/sevencat/SharpBoot

最后再说一次：这套「把 Spring 注解搬进 .NET」的思路不是从我开始，yuzd 的 [Autofac.Annotation](https://github.com/yuzd/Autofac.Annotation) 早就把这条路走通了，值得一看。
