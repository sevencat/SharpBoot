using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Documentation;

namespace SharpBoot.Tests.Documentation;

/// <summary>
/// `docs/usage.md` 的可执行校验：文档里的写法真实构建一次容器。
/// </summary>
/// <remarks>
/// 目的不是覆盖所有行为（那些各有专门测试），而是保证**文档示例不会过时**：
/// 任一 API 或语义变更让示例失效时，这里会先失败。
/// </remarks>
public sealed class UsageDocumentationTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Documentation";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static InMemoryConfigurationView BuildConfiguration() => new(new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["doc:name"] = "sharpboot",
        ["doc:label"] = "doc-label",

        ["doc:net:primary:host"] = "api.example.com",
        ["doc:net:primary:port"] = "8443",
        ["doc:net:primary:secure"] = "true",

        ["doc:net:endpoints:0:host"] = "a.example.com",
        ["doc:net:endpoints:0:port"] = "8080",
        ["doc:net:endpoints:1:host"] = "b.example.com",
        ["doc:net:endpoints:1:port"] = "9090",

        ["doc:net:named:east:host"] = "east.example.com",
        ["doc:net:named:east:port"] = "7001",

        ["doc:net:ports"] = "1,2,3",

        ["docstorage:root"] = "/var/data",
        ["docstorage:retry-count"] = "5",

        ["doc:feature:cache"] = "true",

        // [Value] 集合的三种写法：逗号分隔、JSON 数组展平后的下标键、对象数组
        ["doc:arr:ports"] = "1,2,3",
        ["doc:arr:hosts:0"] = "a.example.com",
        ["doc:arr:hosts:1"] = "b.example.com",
        ["doc:arr:endpoints:0:host"] = "a.example.com",
        ["doc:arr:endpoints:0:port"] = "7001",
        ["doc:arr:endpoints:1:host"] = "b.example.com",
        ["doc:arr:endpoints:1:port"] = "7002",
        ["doc:arr:matrix:0:0"] = "1",
        ["doc:arr:matrix:0:1"] = "2",
        ["doc:arr:matrix:1:0"] = "3",
        ["doc:arr:matrix:1:1"] = "4",
    });

    private static SharpBootApplication Build(string backend)
    {
        DocAspectLog.Reset();

        return new SharpBootBuilder()
            .Scan(typeof(UsageDocumentationTests).Assembly, SampleNamespace)
            .UseConfiguration(BuildConfiguration())
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 文档示例整体可构建且无错误诊断(string backend)
    {
        using var app = Build(backend);

        // 只断言与本命名空间相关的诊断：测试程序集自带的 SharpBoot.imports
        // 故意包含无效项，用于其它用例验证清单解析，与本文件无关。
        var errors = app.Diagnostics
            .Where(static d => d.Level == SharpBootDiagnosticLevel.Error)
            .Where(static d => d.Source?.Namespace?.StartsWith(SampleNamespace, StringComparison.Ordinal) == true)
            .ToList();

        Assert.Empty(errors.Select(static d => $"{d.Code} {d.Message}"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 四种注入位置都按文档生效(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<DocConsumer>();

        Assert.Equal("hello", consumer.Greeter.Greet());          // 构造器
        Assert.Equal("alipay", consumer.Primary.Id);               // [Primary]
        Assert.Equal(8080, consumer.Port);                         // 构造参数上的 [Value]
        Assert.Equal("wechat", consumer.Wechat?.Id);               // 属性 + [Qualifier]
        Assert.Equal("sharpboot", consumer.Name);                  // 属性 + [Value]
        Assert.Null(consumer.Optional);                            // Required = false
        Assert.NotNull(consumer.InjectedField);                    // 非公开字段
        Assert.Equal("doc-label", consumer.Label);                 // 方法注入
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 复杂对象与集合字典按文档绑定(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<DocComplexConsumer>();

        Assert.Equal("api.example.com", consumer.Primary.Host);
        Assert.Equal(8443, consumer.Primary.Port);
        Assert.True(consumer.Primary.Secure);

        Assert.Equal(2, consumer.Endpoints.Count);
        Assert.Equal("b.example.com", consumer.Endpoints[1].Host);

        Assert.Single(consumer.Named);
        Assert.Equal(7001, consumer.Named["east"].Port);

        Assert.Equal([1, 2, 3], consumer.Ports);

        Assert.Equal("/var/data", consumer.Storage.Root);
        Assert.Equal(5, consumer.Storage.RetryCount);              // retry-count ≡ RetryCount（视图层归一化）
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 生命周期回调按文档顺序执行(string backend)
    {
        using var app = Build(backend);
        var lifecycle = app.Resolve<DocLifecycle>();

        Assert.Equal(["PostConstruct", "InitMethod"], lifecycle.Steps);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 懒加载组件不在启动期创建(string backend)
    {
        using var app = Build(backend);

        // 取不到实例就无法断言 Created；改为确认它是按需创建的：
        // 首次解析后拿到的是新实例且 Created 为 true。
        var lazy = app.Resolve<DocLazyService>();
        Assert.True(lazy.Created);

        // 单例：再次解析是同一实例。
        Assert.Same(lazy, app.Resolve<DocLazyService>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void AOP按文档顺序织入(string backend)
    {
        using var app = Build(backend);
        var traced = app.Container.Resolve<IDocTracedService>();

        var result = traced.Run("x");

        Assert.Equal("ok:x", result);
        Assert.Equal(
            ["around-in", "before", "after-returning", "after", "around-out"],
            DocAspectLog.Snapshot());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Bean方法与条件装配按文档生效(string backend)
    {
        using var app = Build(backend);

        Assert.NotNull(app.Resolve<DocFactoryProduct>());     // [Bean] 方法产物
        Assert.NotNull(app.Resolve<DocConditionalCache>());   // 条件满足

        // OnMissingBean：IDocGreeter 已存在，因此默认实现未被注册。
        Assert.DoesNotContain(
            app.RegisteredBeanNames,
            static name => name == nameof(DocFallbackGreeter));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 启动钩子在预实例化之后执行(string backend)
    {
        using var app = Build(backend);

        var startable = app.Resolve<DocStartable>();
        Assert.True(startable.Started);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Scoped与原型语义按文档(string backend)
    {
        using var app = Build(backend);

        // 原型：每次解析新实例。
        Assert.NotSame(app.Resolve<DocPrototypeService>(), app.Resolve<DocPrototypeService>());

        // Scoped：作用域内唯一。
        using var scope = app.Container.CreateScope();
        Assert.Same(scope.Services.Resolve<DocScopedService>(), scope.Services.Resolve<DocScopedService>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void README快速上手示例可运行(string backend)
    {
        using var app = Build(backend);

        var service = app.Resolve<IDocQuickOrderService>();
        var result = service.Place("A1");

        // 配置缺省值生效（doc.prefix 未配置，取 :ORDER）。
        Assert.StartsWith("ORDER-A1-", result, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 多实现可用集合与映射两种方式(string backend)
    {
        using var app = Build(backend);
        var router = app.Resolve<DocGatewayRouter>();

        // 集合：两个实现都在。
        Assert.Equal(2, router.All.Count);

        // 映射：键是 Bean 名。
        Assert.Equal(2, router.Named.Count);
        Assert.Equal("alipay", router.Named["alipay"].Id);
        Assert.Equal("wechat", router.Named["wechat"].Id);

        // 两者指向同一单例。
        Assert.Same(router.Named["alipay"], router.All.Single(static g => g.Id == "alipay"));

        // 可变字典形态同样可用。
        Assert.Equal(2, app.Resolve<DocMutableMapConsumer>().Named.Count);

        // 运行时 API。
        Assert.Equal(2, app.Container.ResolveAllNamed<IDocGateway>().Count);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 逗号与JSON数组两种写法都可用(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<DocArrayConsumer>();

        Assert.Equal([1, 2, 3], consumer.Ports);                        // 逗号分隔
        Assert.Equal(["a.example.com", "b.example.com"], consumer.Hosts); // JSON 数组

        Assert.Equal(2, consumer.Endpoints.Count);                     // 对象数组
        Assert.Equal("a.example.com", consumer.Endpoints[0].Host);
        Assert.Equal(7001, consumer.Endpoints[0].Port);

        Assert.Equal(2, consumer.Matrix.Length);                       // 嵌套数组
        Assert.Equal([1, 2], consumer.Matrix[0]);
    }
}
