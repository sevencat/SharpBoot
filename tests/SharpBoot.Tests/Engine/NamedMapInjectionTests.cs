using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Engine.Collection;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 多实现的两种消费形态：集合（<c>IEnumerable&lt;T&gt;</c>）与
/// 名称映射（<c>IReadOnlyDictionary&lt;string, T&gt;</c>，对应 Spring 的 <c>Map&lt;String, T&gt;</c>）。
/// </summary>
public sealed class NamedMapInjectionTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Collection";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootApplication Build(string backend)
        => new SharpBootBuilder()
            .Scan(typeof(NamedMapInjectionTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

    [Theory]
    [MemberData(nameof(Backends))]
    public void 集合注入拿到全部实现(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<GatewayConsumer>();

        Assert.Equal(2, consumer.List.Count);
        Assert.Equal(["alipay", "wechat"], consumer.List.Select(static g => g.Id).OrderBy(static id => id));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 映射注入按名称索引(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<GatewayConsumer>();

        Assert.Equal(2, consumer.Map.Count);
        Assert.IsType<AlipayGateway>(consumer.Map["alipay"]);
        Assert.IsType<WechatGateway>(consumer.Map["wechat"]);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 映射与集合指向同一单例(string backend)
    {
        using var app = Build(backend);
        var consumer = app.Resolve<GatewayConsumer>();

        // 同一实现既在集合里又在映射里，且与按名解析是同一个实例。
        Assert.Same(consumer.Map["alipay"], consumer.List.Single(static g => g.Id == "alipay"));
        Assert.Same(consumer.Map["alipay"], app.Container.Resolve<IGateway>("alipay"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 三种字典声明形态都可用(string backend)
    {
        using var app = Build(backend);

        Assert.Equal(2, app.Resolve<GatewayConsumer>().Map.Count);        // IReadOnlyDictionary
        Assert.Equal(2, app.Resolve<MutableMapConsumer>().Map.Count);     // IDictionary
        Assert.Equal(2, app.Resolve<ConcreteMapConsumer>().Map.Count);    // Dictionary
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 容器API可直接取映射(string backend)
    {
        using var app = Build(backend);

        var named = app.Container.ResolveAllNamed<IGateway>();

        Assert.Equal(2, named.Count);
        Assert.Equal("alipay", named["alipay"].Id);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 无名注册不进入映射(string backend)
    {
        using var app = Build(backend);

        // 引擎为每个组件都推导了名称，因此这里的键是「显式名称」，不会出现无关键或 [Primary] 键。
        var named = app.Container.ResolveAllNamed<IGateway>();

        Assert.DoesNotContain(ServiceKey.PrimaryName, named.Keys);
        Assert.All(named.Values, static value => Assert.IsAssignableFrom<IGateway>(value));
    }
}
