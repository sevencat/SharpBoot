using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Engine.Samples;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 生命周期编排：回调顺序、异步回调、预实例化、后置处理器、启动钩子与销毁。
/// </summary>
public sealed class LifecycleTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static SharpBootApplication Start()
        => new SharpBootBuilder()
            .Scan(typeof(LifecycleTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => new SharpBootContainerBackend(activator))
            .Build();

    [Fact]
    public void 回调顺序为构造到注入到初始化()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        var entries = log.Entries.Where(e => e.StartsWith(nameof(LifecycleBean), StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(
            [
                $"{nameof(LifecycleBean)}.ctor",
                $"{nameof(LifecycleBean)}.PostConstruct",
                $"{nameof(LifecycleBean)}.InitMethod",
            ],
            entries);
    }

    [Fact]
    public void 异步初始化回调被同步等待()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        Assert.Contains(
            $"{nameof(AsyncLifecycleBean)}.PostConstruct",
            log.Entries);
    }

    [Fact]
    public void 释放时逆序执行销毁回调()
    {
        var app = Start();
        var log = app.Resolve<LifecycleLog>();

        app.Dispose();

        var destroys = log.Entries
            .Where(e => e.EndsWith(".PreDestroy", StringComparison.Ordinal)
                || e.EndsWith(".DestroyMethod", StringComparison.Ordinal))
            .ToArray();

        // 同一个 Bean 内 PreDestroy 先于 DestroyMethod。
        var beanDestroys = destroys.Where(e => e.StartsWith(nameof(LifecycleBean), StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(
            [
                $"{nameof(LifecycleBean)}.PreDestroy",
                $"{nameof(LifecycleBean)}.DestroyMethod",
            ],
            beanDestroys);
    }

    [Fact]
    public void 重复释放只执行一次销毁()
    {
        var app = Start();
        var log = app.Resolve<LifecycleLog>();

        app.Dispose();
        var countAfterFirst = log.Entries.Count(e => e == $"{nameof(LifecycleBean)}.PreDestroy");
        app.Dispose();

        Assert.Equal(1, countAfterFirst);
        Assert.Equal(
            1,
            log.Entries.Count(e => e == $"{nameof(LifecycleBean)}.PreDestroy"));
    }

    [Fact]
    public void 单例默认预实例化()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        Assert.Contains($"{nameof(EagerProbe)}.ctor", log.Entries);
        Assert.Contains($"{nameof(LifecycleBean)}.ctor", log.Entries);
    }

    [Fact]
    public void Lazy组件不参与预实例化()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        Assert.DoesNotContain($"{nameof(LazyEagerProbe)}.ctor", log.Entries);
    }

    [Fact]
    public void 原型组件不参与预实例化()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        Assert.DoesNotContain($"{nameof(PrototypeProbe)}.ctor", log.Entries);
    }

    [Fact]
    public void 后置处理器在初始化后改写实例()
    {
        using var app = Start();

        var bean = app.Resolve<PostProcessedBean>();

        Assert.Equal("processed", bean.Mark);
        Assert.True(MarkingPostProcessor.WasCalled);
    }

    [Fact]
    public void 启动钩子按Index升序执行()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        var first = log.Entries.ToList().IndexOf("startable.first");
        var second = log.Entries.ToList().IndexOf("startable.second");

        Assert.True(first >= 0 && second >= 0);
        Assert.True(first < second, "Index 100 必须先于 Index 200");
    }

    [Fact]
    public void 启动钩子在预实例化之后执行()
    {
        using var app = Start();
        var log = app.Resolve<LifecycleLog>();

        var eagerIndex = log.Entries.ToList().IndexOf($"{nameof(EagerProbe)}.ctor");
        var startableIndex = log.Entries.ToList().IndexOf("startable.first");

        Assert.True(eagerIndex >= 0 && startableIndex >= 0);
        Assert.True(eagerIndex < startableIndex);
    }

    [Fact]
    public void 依赖缺失不阻止启动()
    {
        using var app = Start();

        // [DependsOn(typeof(IComparable))] 指向未注册的类型，只应产生诊断，不应启动失败。
        Assert.NotNull(app.Resolve<DependsOnMissing>());
    }
}
