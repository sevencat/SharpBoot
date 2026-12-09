using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Engine.SelfScope;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 容器自解析（<c>IContainer</c>/<c>IServiceScope</c> 可注入）、Scoped 根容器拦截、
/// 以及 <c>[Lazy]</c> 与 <c>[PostConstruct]</c> 的组合语义。
/// </summary>
/// <remarks>
/// 三个后端相关行为都在这里跨后端验证：DryIoc 与 Autofac 对「根容器算不算作用域」
/// 的默认处理不同，靠规格测试锁住一致行为。
/// </remarks>
public sealed class SelfAndScopeTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.SelfScope";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootApplication Build(string backend)
    {
        return new SharpBootBuilder()
            .Scan(typeof(SelfAndScopeTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 容器可以注入并能解析其它服务(string backend)
    {
        using var app = Build(backend);

        var aware = app.Resolve<ContainerAware>();

        Assert.NotNull(aware.Container);
        Assert.IsAssignableFrom<IContainer>(aware.Container);
        Assert.Equal("target", aware.Container.Resolve<ITarget>().Id);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 应用层也能解析容器自身(string backend)
    {
        using var app = Build(backend);

        // SelfResolvingContainerView 短路：直接解析 IContainer 也能拿到视图。
        var container = app.Container.Resolve<IContainer>();

        Assert.NotNull(container);
        Assert.Equal("target", container.Resolve<ITarget>().Id);
        Assert.True(app.Container.IsRegistered(ServiceKey.Of<IContainer>()));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 作用域可以注入且不拥有真实作用域(string backend)
    {
        using var app = Build(backend);
        using var scope = app.Container.CreateScope();

        var aware = scope.Services.Resolve<ScopeAware>();
        var thing = aware.Scope.Services.Resolve<ScopedThing>();

        Assert.NotNull(thing);

        // 释放注入得到的 IServiceScope 包装不应拆掉真实作用域：
        // 之后仍能从真正的作用域解析同一个 Scoped 实例。
        aware.Scope.Dispose();
        Assert.Same(thing, scope.Services.Resolve<ScopedThing>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 从根容器解析Scoped明确失败(string backend)
    {
        using var app = Build(backend);

        var error = Assert.Throws<InjectionException>(() => app.Container.Resolve<ScopedThing>());

        // 两个后端给出同一条可操作的消息，而不是一个静默退化、一个抛底层错误码。
        Assert.Contains("IServiceScope", error.Message, StringComparison.Ordinal);
        Assert.Contains("Scoped", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 单例注入Scoped被拦截(string backend)
    {
        using var app = Build(backend);

        // 单例在根容器创建，若允许注入 Scoped 就会把它的生命周期延长到整个应用。
        var error = Assert.Throws<InjectionException>(() => app.Resolve<SingletonNeedsScoped>());

        Assert.Contains("IServiceScope", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 作用域内解析Scoped正常(string backend)
    {
        using var app = Build(backend);
        using var scope = app.Container.CreateScope();

        var first = scope.Services.Resolve<ScopedThing>();
        var second = scope.Services.Resolve<ScopedThing>();

        Assert.Same(first, second);
        Assert.False(first.Disposed);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 懒加载组件构建期不创建_首次解析才创建并执行后置回调(string backend)
    {
        LifecycleLog.Reset();
        using var app = Build(backend);

        // 构建完成后：[Lazy] 的组件没有被创建，[PostConstruct] 当然也没执行。
        Assert.DoesNotContain("ctor", LifecycleLog.Snapshot());

        // eager 的组件则在构建期已完成创建 + 后置回调。
        Assert.Contains("eager-ctor", LifecycleLog.Snapshot());
        Assert.Contains("eager-PostConstruct", LifecycleLog.Snapshot());

        _ = app.Resolve<LazyWithInit>();
        Assert.Equal(1, LifecycleLog.Snapshot().Count(static entry => entry == "ctor"));
        Assert.Equal(1, LifecycleLog.Snapshot().Count(static entry => entry == "PostConstruct"));

        // 单例：再解析不会重复创建与回调。
        _ = app.Resolve<LazyWithInit>();
        Assert.Equal(1, LifecycleLog.Snapshot().Count(static entry => entry == "ctor"));
        Assert.Equal(1, LifecycleLog.Snapshot().Count(static entry => entry == "PostConstruct"));
    }
}
