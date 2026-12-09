using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Documentation;

// 本文件是 docs/usage.md 的「可编译校验」：文档里出现的写法在这里各出现一次，
// 由 UsageDocumentationTests 真实构建一次容器来验证语法与行为一致。
// 若某个 API 变更导致文档示例失效，这里会先编译失败。

/// <summary>文档示例：服务接口。</summary>
public interface IDocGreeter
{
    /// <summary>问候。</summary>
    /// <returns>文本。</returns>
    string Greet();
}

/// <summary>文档示例：单实现组件。</summary>
[Service]
public sealed class DocGreeter : IDocGreeter
{
    /// <inheritdoc />
    public string Greet() => "hello";
}

/// <summary>文档示例：支付网关接口。</summary>
public interface IDocPayment
{
    /// <summary>网关标识。</summary>
    string Id { get; }
}

/// <summary>文档示例：主候选实现。</summary>
[Service("alipay")]
[Primary]
public sealed class DocAlipayGateway : IDocPayment
{
    /// <inheritdoc />
    public string Id => "alipay";
}

/// <summary>文档示例：非主候选实现。</summary>
[Service("wechat")]
public sealed class DocWechatGateway : IDocPayment
{
    /// <inheritdoc />
    public string Id => "wechat";
}

/// <summary>文档示例：配置节对象。</summary>
public sealed class DocEndpointOptions
{
    /// <summary>主机。</summary>
    public string? Host { get; set; }

    /// <summary>端口。</summary>
    public int Port { get; set; }

    /// <summary>是否启用 TLS。</summary>
    public bool Secure { get; set; }
}

/// <summary>文档示例：强类型配置绑定。</summary>
[ConfigurationProperties("docstorage")]
public sealed class DocStorageOptions
{
    /// <summary>根路径。</summary>
    public string? Root { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }
}

/// <summary>文档示例：四种注入位置 + 各种 [Value] 写法。</summary>
[Component]
public sealed class DocConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="greeter">构造器注入。</param>
    /// <param name="primary">按 [Primary] 选中的候选。</param>
    /// <param name="port">标量配置。</param>
    public DocConsumer(
        IDocGreeter greeter,
        IDocPayment primary,
        [Value("${doc.port:8080}")] int port)
    {
        Greeter = greeter;
        Primary = primary;
        Port = port;
    }

    /// <summary>构造器注入结果。</summary>
    public IDocGreeter Greeter { get; }

    /// <summary>[Primary] 结果。</summary>
    public IDocPayment Primary { get; }

    /// <summary>配置结果。</summary>
    public int Port { get; }

    /// <summary>属性注入 + 按名限定。</summary>
    [Autowired]
    [Qualifier("wechat")]
    public IDocPayment? Wechat { get; set; }

    /// <summary>属性注入 + 配置。</summary>
    [Value("${doc.name}")]
    public string? Name { get; set; }

    /// <summary>可选注入。</summary>
    [Autowired(Required = false)]
    public IComparable? Optional { get; set; }

    /// <summary>字段注入（非公开）。</summary>
    /// <remarks>必须显式赋初值，否则编译器报 CS0649「从未对字段赋值」。</remarks>
    [Autowired]
    internal IDocGreeter? InjectedField = null;

    /// <summary>方法注入。</summary>
    [Autowired]
    public void Initialize([Value("${doc.label}")] string label) => Label = label;

    /// <summary>方法注入结果。</summary>
    public string? Label { get; private set; }
}

/// <summary>文档示例：复杂对象与集合绑定。</summary>
[Component]
public sealed class DocComplexConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="primary">整节绑定的实体。</param>
    /// <param name="endpoints">实体集合。</param>
    /// <param name="named">只读字典。</param>
    /// <param name="ports">逗号分隔的列表。</param>
    /// <param name="storage">强类型配置绑定。</param>
    public DocComplexConsumer(
        [Value("${doc.net.primary}")] DocEndpointOptions primary,
        [Value("${doc.net.endpoints}")] IReadOnlyList<DocEndpointOptions> endpoints,
        [Value("${doc.net.named}")] IReadOnlyDictionary<string, DocEndpointOptions> named,
        [Value("${doc.net.ports}")] List<int> ports,
        DocStorageOptions storage)
    {
        Primary = primary;
        Endpoints = endpoints;
        Named = named;
        Ports = ports;
        Storage = storage;
    }

    /// <summary>整节绑定结果。</summary>
    public DocEndpointOptions Primary { get; }

    /// <summary>集合绑定结果。</summary>
    public IReadOnlyList<DocEndpointOptions> Endpoints { get; }

    /// <summary>字典绑定结果。</summary>
    public IReadOnlyDictionary<string, DocEndpointOptions> Named { get; }

    /// <summary>逗号集合结果。</summary>
    public List<int> Ports { get; }

    /// <summary>配置绑定结果。</summary>
    public DocStorageOptions Storage { get; }
}

/// <summary>文档示例：生命周期回调。</summary>
[Component(InitMethod = nameof(Start), DestroyMethod = nameof(Stop))]
public sealed class DocLifecycle
{
    /// <summary>回调顺序记录。</summary>
    public List<string> Steps { get; } = [];

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void AfterInjection() => Steps.Add("PostConstruct");

    /// <summary>初始化方法。</summary>
    public void Start() => Steps.Add("InitMethod");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void BeforeShutdown() => Steps.Add("PreDestroy");

    /// <summary>销毁方法。</summary>
    public void Stop() => Steps.Add("DestroyMethod");
}

/// <summary>文档示例：懒加载组件。</summary>
[Component]
[Lazy]
public sealed class DocLazyService
{
    /// <summary>创建实例。</summary>
    public DocLazyService() => Created = true;

    /// <summary>是否已创建。</summary>
    public bool Created { get; }
}

/// <summary>文档示例：Scoped 组件。</summary>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class DocScopedService
{
}

/// <summary>文档示例：原型组件。</summary>
[Component]
[Scope(BeanLifetime.Prototype)]
public sealed class DocPrototypeService
{
}

/// <summary>文档示例：声明顺序依赖。</summary>
[Component]
[Order(10)]
[DependsOn(typeof(DocGreeter))]
public sealed class DocOrderedService
{
}

/// <summary>文档示例：AOP 服务接口。</summary>
public interface IDocTracedService
{
    /// <summary>执行业务。</summary>
    /// <param name="input">输入。</param>
    /// <returns>结果。</returns>
    string Run(string input);
}

/// <summary>文档示例：被织入的服务。</summary>
[Service("docTraced")]
public sealed class DocTracedService : IDocTracedService
{
    /// <inheritdoc />
    public string Run(string input) => "ok:" + input;
}

/// <summary>文档示例：完整切面。</summary>
[Aspect(Order = 0)]
[Component]
public sealed class DocAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("execution(* DocTracedService.*(..))")]
    public void Watch()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void Before() => DocAspectLog.Add("before");

    /// <summary>环绕通知。</summary>
    /// <param name="invocation">调用视图。</param>
    /// <param name="proceed">继续执行。</param>
    /// <returns>目标返回值。</returns>
    [Around]
    public async Task<object?> Around(IAspectInvocation invocation, Func<Task<object?>> proceed)
    {
        DocAspectLog.Add("around-in");
        var result = await proceed().ConfigureAwait(false);
        DocAspectLog.Add("around-out");
        return result;
    }

    /// <summary>返回通知。</summary>
    [AfterReturning]
    public void AfterReturning() => DocAspectLog.Add("after-returning");

    /// <summary>后置通知。</summary>
    [After]
    public void After() => DocAspectLog.Add("after");
}

/// <summary>文档示例：切面记录。</summary>
public static class DocAspectLog
{
    private static readonly List<string> Items = [];

    /// <summary>追加。</summary>
    /// <param name="item">内容。</param>
    public static void Add(string item)
    {
        lock (Items)
        {
            Items.Add(item);
        }
    }

    /// <summary>快照。</summary>
    /// <returns>记录。</returns>
    public static IReadOnlyList<string> Snapshot()
    {
        lock (Items)
        {
            return [.. Items];
        }
    }

    /// <summary>清空。</summary>
    public static void Reset()
    {
        lock (Items)
        {
            Items.Clear();
        }
    }
}

/// <summary>文档示例：配置类 + [Bean] 方法。</summary>
[Configuration]
public sealed class DocConfiguration
{
    /// <summary>工厂方法注册。</summary>
    /// <returns>组件实例。</returns>
    [Bean("docFactory")]
    public DocFactoryProduct Product() => new();
}

/// <summary>文档示例：工厂方法产物。</summary>
public sealed class DocFactoryProduct
{
}

/// <summary>文档示例：条件装配。</summary>
[Service]
[ConditionalOnProperty("doc.feature.cache", HavingValue = "true")]
public sealed class DocConditionalCache
{
}

/// <summary>文档示例：缺失时才注册的默认实现。</summary>
[Service]
[ConditionalOnMissingBean(Types = [typeof(IDocGreeter)])]
public sealed class DocFallbackGreeter : IDocGreeter
{
    /// <inheritdoc />
    public string Greet() => "fallback";
}

/// <summary>文档示例：启动钩子。</summary>
[Component]
public sealed class DocStartable : IOrderedStartable
{
    /// <summary>是否已执行。</summary>
    public bool Started { get; private set; }

    /// <inheritdoc />
    public int Index => 10;

    /// <inheritdoc />
    public void Start() => Started = true;
}

// ── README「快速上手」的可编译校验 ──────────────────────────────

/// <summary>README 快速上手：订单服务接口。</summary>
public interface IDocQuickOrderService
{
    /// <summary>下单。</summary>
    /// <param name="id">订单号。</param>
    /// <returns>结果。</returns>
    string Place(string id);
}

/// <summary>README 快速上手：时钟。</summary>
public interface IDocQuickClock
{
    /// <summary>当前时间。</summary>
    DateTime Now { get; }
}

/// <summary>README 快速上手：时钟实现。</summary>
[Component]
public sealed class DocQuickClock : IDocQuickClock
{
    /// <inheritdoc />
    public DateTime Now => System.DateTime.Now;
}

/// <summary>README 快速上手：带配置与依赖注入的服务。</summary>
[Service]
public sealed class DocQuickOrderService(
    [Value("${doc.prefix:ORDER}")] string prefix,
    IDocQuickClock clock) : IDocQuickOrderService
{
    /// <inheritdoc />
    public string Place(string id) => $"{prefix}-{id}-{clock.Now:HHmmss}";
}

// ── 多实现：集合与映射 ──────────────────────────────────────────

/// <summary>文档示例：多实现的网关接口。</summary>
public interface IDocGateway
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>文档示例：具名实现之一。</summary>
[Service("alipay")]
public sealed class DocAliGateway : IDocGateway
{
    /// <inheritdoc />
    public string Id => "alipay";
}

/// <summary>文档示例：具名实现之二。</summary>
[Service("wechat")]
public sealed class DocWxGateway : IDocGateway
{
    /// <inheritdoc />
    public string Id => "wechat";
}

/// <summary>文档示例：同时注入集合与映射。</summary>
[Component]
public sealed class DocGatewayRouter
{
    /// <summary>创建实例。</summary>
    /// <param name="all">全部实现。</param>
    /// <param name="named">名称到实现。</param>
    public DocGatewayRouter(
        IEnumerable<IDocGateway> all,
        IReadOnlyDictionary<string, IDocGateway> named)
    {
        All = [.. all];
        Named = named;
    }

    /// <summary>集合注入结果。</summary>
    public IReadOnlyList<IDocGateway> All { get; }

    /// <summary>映射注入结果。</summary>
    public IReadOnlyDictionary<string, IDocGateway> Named { get; }
}

/// <summary>文档示例：可变字典形态。</summary>
[Component]
public sealed class DocMutableMapConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="named">可变字典。</param>
    public DocMutableMapConsumer(IDictionary<string, IDocGateway> named) => Named = named;

    /// <summary>注入结果。</summary>
    public IDictionary<string, IDocGateway> Named { get; }
}

// ── [Value] 的集合写法 ──────────────────────────────────────────

/// <summary>文档示例：数组绑定的端点。</summary>
public sealed class DocArrayEndpoint
{
    /// <summary>主机。</summary>
    public string? Host { get; set; }

    /// <summary>端口。</summary>
    public int Port { get; set; }
}

/// <summary>文档示例：逗号分隔 / JSON 数组 / 对象数组三种写法。</summary>
[Component]
public sealed class DocArrayConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="ports">逗号分隔。</param>
    /// <param name="hosts">JSON 数组。</param>
    /// <param name="endpoints">对象数组。</param>
    /// <param name="matrix">嵌套数组。</param>
    public DocArrayConsumer(
        [Value("${doc.arr.ports}")] List<int> ports,
        [Value("${doc.arr.hosts}")] IReadOnlyList<string> hosts,
        [Value("${doc.arr.endpoints}")] List<DocArrayEndpoint> endpoints,
        [Value("${doc.arr.matrix}")] int[][] matrix)
    {
        Ports = ports;
        Hosts = hosts;
        Endpoints = endpoints;
        Matrix = matrix;
    }

    /// <summary>逗号分隔结果。</summary>
    public List<int> Ports { get; }

    /// <summary>数组结果。</summary>
    public IReadOnlyList<string> Hosts { get; }

    /// <summary>对象数组结果。</summary>
    public List<DocArrayEndpoint> Endpoints { get; }

    /// <summary>嵌套数组结果。</summary>
    public int[][] Matrix { get; }
}
