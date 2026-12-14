using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;

namespace SharpBoot.Tests.Configuration;

/// <summary>被 <c>[Value]</c> 绑定的复杂对象。</summary>
public sealed class EndpointOptions
{
    /// <summary>主机名。</summary>
    public string? Host { get; set; }

    /// <summary>端口。</summary>
    public int Port { get; set; }

    /// <summary>是否启用 TLS。</summary>
    public bool Secure { get; set; }
}

/// <summary>含集合与字典的配置节。</summary>
public sealed class ComplexOptions
{
    /// <summary>主端点。</summary>
    public EndpointOptions? Primary { get; set; }

    /// <summary>备用端点数组。</summary>
    public EndpointOptions[]? Fallbacks { get; set; }

    /// <summary>只读列表形态。</summary>
    public IReadOnlyList<string>? Tags { get; set; }

    /// <summary>接口列表形态。</summary>
    public IList<int>? Ports { get; set; }

    /// <summary>只读字典形态。</summary>
    public IReadOnlyDictionary<string, EndpointOptions>? Named { get; set; }
}

/// <summary>用 <c>[Value]</c> 接收复杂对象与集合的组件。</summary>
[Component]
public sealed class ComplexConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="primary">整节绑定的实体。</param>
    /// <param name="endpoints">实体列表。</param>
    /// <param name="tags">只读列表。</param>
    /// <param name="ports">接口列表。</param>
    /// <param name="named">只读字典。</param>
    /// <param name="scalarPorts">逗号分隔的列表（保持原有行为）。</param>
    public ComplexConsumer(
        [Value("${net.primary}")] EndpointOptions primary,
        [Value("${net.endpoints}")] List<EndpointOptions> endpoints,
        [Value("${net.tags}")] IReadOnlyList<string> tags,
        [Value("${net.ports}")] IList<int> ports,
        [Value("${net.named}")] IReadOnlyDictionary<string, EndpointOptions> named,
        [Value("${net.scalar-ports}")] List<int> scalarPorts)
    {
        Primary = primary;
        Endpoints = endpoints;
        Tags = tags;
        Ports = ports;
        Named = named;
        ScalarPorts = scalarPorts;
    }

    /// <summary>整节绑定的实体。</summary>
    public EndpointOptions Primary { get; }

    /// <summary>实体列表。</summary>
    public List<EndpointOptions> Endpoints { get; }

    /// <summary>只读列表。</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>接口列表。</summary>
    public IList<int> Ports { get; }

    /// <summary>只读字典。</summary>
    public IReadOnlyDictionary<string, EndpointOptions> Named { get; }

    /// <summary>逗号分隔的列表。</summary>
    public List<int> ScalarPorts { get; }
}

/// <summary>
/// <c>[Value]</c> 的复杂对象与集合形态：从配置节绑定，而不是「文本 → 类型」转换。
/// </summary>
public sealed class ValueComplexBindingTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Configuration";

    private static IContainer Build()
    {
        var app = new SharpBootBuilder()
            .Scan(typeof(ValueComplexBindingTests).Assembly, SampleNamespace)
            .UseConfiguration(BuildView())
            .UseBackend(activator => new SharpBootContainerBackend(activator))
            .Build();

        return app.Container;
    }

    private static InMemoryConfigurationView BuildView() => new(new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["net:primary:host"] = "api.example.com",
        ["net:primary:port"] = "8443",
        ["net:primary:secure"] = "true",

        ["net:endpoints:0:host"] = "a.example.com",
        ["net:endpoints:0:port"] = "8080",
        ["net:endpoints:1:host"] = "b.example.com",
        ["net:endpoints:1:port"] = "9090",

        ["net:tags:0"] = "alpha",
        ["net:tags:1"] = "beta",

        ["net:ports"] = "1, 2, 3",

        ["net:named:east:host"] = "east.example.com",
        ["net:named:east:port"] = "7001",
        ["net:named:west:host"] = "west.example.com",
        ["net:named:west:port"] = "7002",

        ["net:scalar-ports"] = "5000,5001",
    });

    [Fact]
    public void 整节绑定到复杂对象()
    {
        using var container = Build();
        var consumer = container.Resolve<ComplexConsumer>();

        Assert.Equal("api.example.com", consumer.Primary.Host);
        Assert.Equal(8443, consumer.Primary.Port);
        Assert.True(consumer.Primary.Secure);
    }

    [Fact]
    public void 实体列表按序绑定()
    {
        using var container = Build();
        var consumer = container.Resolve<ComplexConsumer>();

        Assert.Equal(2, consumer.Endpoints.Count);
        Assert.Equal("a.example.com", consumer.Endpoints[0].Host);
        Assert.Equal(8080, consumer.Endpoints[0].Port);
        Assert.Equal("b.example.com", consumer.Endpoints[1].Host);
    }

    [Fact]
    public void 只读列表与接口列表都能绑定()
    {
        using var container = Build();
        var consumer = container.Resolve<ComplexConsumer>();

        Assert.Equal(["alpha", "beta"], consumer.Tags);
        Assert.Equal([1, 2, 3], consumer.Ports);
    }

    [Fact]
    public void 只读字典按子节点名绑定()
    {
        using var container = Build();
        var consumer = container.Resolve<ComplexConsumer>();

        Assert.Equal(2, consumer.Named.Count);
        Assert.Equal("east.example.com", consumer.Named["east"].Host);
        Assert.Equal(7002, consumer.Named["west"].Port);
    }

    [Fact]
    public void 逗号分隔列表保持原有文本转换行为()
    {
        using var container = Build();
        var consumer = container.Resolve<ComplexConsumer>();

        Assert.Equal([5000, 5001], consumer.ScalarPorts);
    }
}
