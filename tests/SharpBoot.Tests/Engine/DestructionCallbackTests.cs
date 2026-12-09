using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Engine.Destruction;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 销毁回调的触发时机：单例在应用关闭、Scoped 在作用域释放、原型不跟踪（对齐 Spring）。
/// </summary>
public sealed class DestructionCallbackTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Destruction";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootApplication Build(string backend)
    {
        DestroyTrace.Reset();

        return new SharpBootBuilder()
            .Scan(typeof(DestructionCallbackTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Scoped在作用域释放时执行销毁回调(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        _ = scope.Services.Resolve<ScopedLifecycleBean>();
        DestroyTrace.Reset();

        scope.Dispose();

        var trace = DestroyTrace.Snapshot();

        // [PreDestroy] 先于 DestroyMethod，且都在容器的 IDisposable 释放之前。
        Assert.Contains("Scoped.PreDestroy", trace);
        Assert.Contains("Scoped.DestroyMethod", trace);
        Assert.True(
            trace.ToList().IndexOf("Scoped.PreDestroy") < trace.ToList().IndexOf("Scoped.DestroyMethod"),
            "PreDestroy 应先于 DestroyMethod：" + string.Join(" -> ", trace));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Scoped的命名销毁方法也被调用(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        _ = scope.Services.Resolve<ScopedNamedLifecycleBean>();
        DestroyTrace.Reset();

        scope.Dispose();

        Assert.Contains("Named.Stop", DestroyTrace.Snapshot());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Scoped销毁回调只执行一次(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        _ = scope.Services.Resolve<ScopedLifecycleBean>();
        DestroyTrace.Reset();

        scope.Dispose();
        scope.Dispose();   // 重复释放不应再触发

        Assert.Equal(1, DestroyTrace.Snapshot().Count(static entry => entry == "Scoped.PreDestroy"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 单例在应用关闭时执行销毁回调(string backend)
    {
        var app = Build(backend);
        _ = app.Resolve<SingletonLifecycleBean>();

        DestroyTrace.Reset();
        app.Dispose();

        var trace = DestroyTrace.Snapshot();
        Assert.Contains("Singleton.PreDestroy", trace);

        // IDisposable 也要被释放，且在注解回调之后（回调里可能还要用资源）。
        Assert.Contains("Singleton.Dispose", trace);
        Assert.True(
            trace.ToList().IndexOf("Singleton.PreDestroy") < trace.ToList().IndexOf("Singleton.Dispose"),
            "PreDestroy 应先于 Dispose：" + string.Join(" -> ", trace));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 根作用域的Scoped在容器释放时执行销毁回调(string backend)
    {
        var app = Build(backend);
        _ = app.Resolve<ScopedLifecycleBean>();

        DestroyTrace.Reset();
        app.Dispose();

        var trace = DestroyTrace.Snapshot();

        // 根容器也是作用域：从根解析的 Scoped 实例随容器释放，
        // 注解回调与 IDisposable 都不能漏（DryIoc 没有原生根作用域，需要显式兜底）。
        Assert.Contains("Scoped.PreDestroy", trace);
        Assert.Contains("Scoped.DestroyMethod", trace);
        Assert.Contains("Scoped.Dispose", trace);
        Assert.True(
            trace.ToList().IndexOf("Scoped.PreDestroy") < trace.ToList().IndexOf("Scoped.Dispose"),
            "PreDestroy 应先于 Dispose：" + string.Join(" -> ", trace));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 原型不执行销毁回调(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        _ = scope.Services.Resolve<PrototypeLifecycleBean>();
        DestroyTrace.Reset();

        scope.Dispose();

        // 与 Spring 一致：容器不跟踪 prototype 的销毁。
        // 但 [PostConstruct] 在创建时仍然执行（见下一个用例），这里只断言销毁。
        Assert.DoesNotContain("Prototype.PreDestroy", DestroyTrace.Snapshot());
        Assert.DoesNotContain("Prototype.Dispose", DestroyTrace.Snapshot());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 原型仍执行初始化回调(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        DestroyTrace.Reset();
        _ = scope.Services.Resolve<PrototypeLifecycleBean>();

        Assert.Contains("Prototype.PostConstruct", DestroyTrace.Snapshot());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 不同作用域的Scoped实例各自执行销毁(string backend)
    {
        using var app = Build(backend);

        var first = app.Container.CreateScope();
        _ = first.Services.Resolve<ScopedLifecycleBean>();

        var second = app.Container.CreateScope();
        _ = second.Services.Resolve<ScopedLifecycleBean>();

        DestroyTrace.Reset();
        first.Dispose();
        Assert.Equal(1, DestroyTrace.Snapshot().Count(static e => e == "Scoped.PreDestroy"));

        DestroyTrace.Reset();
        second.Dispose();
        Assert.Equal(1, DestroyTrace.Snapshot().Count(static e => e == "Scoped.PreDestroy"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 注解回调先于容器的Dispose(string backend)
    {
        using var app = Build(backend);
        var scope = app.Container.CreateScope();

        _ = scope.Services.Resolve<ScopedLifecycleBean>();
        DestroyTrace.Reset();

        scope.Dispose();

        var trace = DestroyTrace.Snapshot().ToList();

        // 顺序很重要：先跑 [PreDestroy]/DestroyMethod 再让容器 Dispose 实例，
        // 否则回调里访问的资源已经被释放。DryIoc 的 disposalOrder 需要显式调小才能保证这点。
        var preDestroy = trace.IndexOf("Scoped.PreDestroy");
        var destroyMethod = trace.IndexOf("Scoped.DestroyMethod");
        var dispose = trace.IndexOf("Scoped.Dispose");

        Assert.True(preDestroy >= 0, "应执行 PreDestroy：" + string.Join(" -> ", trace));
        Assert.True(destroyMethod >= 0, "应执行 DestroyMethod：" + string.Join(" -> ", trace));
        Assert.True(dispose >= 0, "容器应释放 IDisposable 实例：" + string.Join(" -> ", trace));

        Assert.True(preDestroy < destroyMethod, "PreDestroy 应先于 DestroyMethod：" + string.Join(" -> ", trace));
        Assert.True(destroyMethod < dispose, "DestroyMethod 应先于 Dispose：" + string.Join(" -> ", trace));
    }
}
