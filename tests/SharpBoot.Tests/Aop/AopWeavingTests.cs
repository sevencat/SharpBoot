using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.Configuration;
using SharpBoot.Engine;

namespace SharpBoot.Tests.Aop.Weaving;

/// <summary>
/// AOP 织入规格：从扫描到解析的完整链路，而不是只测代理工厂本身。
/// </summary>
/// <remarks>
/// 这些用例是「给类标了切面却不生效」这类缺陷的回归防线：
/// 断言的是<b>通过接口解析</b>得到的行为，与 docs/decisions.md §7 一致。
/// </remarks>
public sealed class AopWeavingTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Aop.Weaving";

    private static SharpBootApplication Build(string backend = "Autofac")
    {
        WeavingLog.Reset();

        return new SharpBootBuilder()
            .Scan(typeof(AopWeavingTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => backend == "DryIoc"
                ? new SharpBoot.DryIoc.DryIocContainerBackend(activator)
                : new AutofacContainerBackend(activator))
            .Build();
    }

    [Theory]
    [InlineData("Autofac")]
    [InlineData("DryIoc")]
    public void 通过接口调用时按顺序执行通知链(string backend)
    {
        using var app = Build(backend);

        var service = app.Container.Resolve<IOrderService>();
        var result = service.Place("A1");

        Assert.Equal("ok:A1", result);
        Assert.Equal(
            ["around-in", "before", "target", "after-returning", "after", "around-out"],
            WeavingLog.Snapshot());
    }

    [Fact]
    public void 异常路径执行AfterThrowing与After且原异常抛出()
    {
        using var app = Build();
        var service = app.Container.Resolve<IOrderService>();

        var error = Assert.Throws<InvalidOperationException>(service.Fail);

        // 异常必须原样抛出：通知不能把它包装成 TargetInvocationException。
        Assert.Equal("boom", error.Message);
        Assert.Equal(
            ["around-in", "before", "target", "after-throwing", "after"],
            WeavingLog.Snapshot());
    }

    [Fact]
    public void 类级IgnoreAop排除全部切面()
    {
        using var app = Build();

        var service = app.Container.Resolve<IIgnoredService>();
        service.Run();

        // 没有代理：拿到的是实现类型本身，通知一次都没执行。
        Assert.IsType<IgnoredService>(service);
        Assert.Equal(["target"], WeavingLog.Snapshot());
    }

    [Fact]
    public void 方法级IgnoreAop只排除被标记的方法()
    {
        using var app = Build();
        var service = app.Container.Resolve<IPartialService>();

        service.Skipped();
        Assert.Equal(["skipped"], WeavingLog.Snapshot());

        WeavingLog.Reset();
        service.Tracked();
        Assert.Equal(["before", "tracked"], WeavingLog.Snapshot());
    }

    [Fact]
    public void 没有接口时降级并记SB1002诊断()
    {
        using var app = Build();

        // 按实现类型解析：不做类代理，但必须留痕而不是静默。
        var service = app.Container.Resolve<NoInterfaceService>();
        service.Run();

        Assert.Equal(["target"], WeavingLog.Snapshot());
        Assert.IsType<NoInterfaceService>(service);
        Assert.Contains(
            app.Diagnostics,
            d => d.Code == DiagnosticCodes.AspectSkippedNoInterface
                && d.Source == typeof(NoInterfaceService));
    }

    [Fact]
    public void 环绕通知不调用proceed时短路目标方法()
    {
        using var app = Build();

        var service = app.Container.Resolve<ICachedService>();

        Assert.Equal("cached", service.Get());
        Assert.Empty(WeavingLog.Snapshot());
    }

    [Fact]
    public void 单例重复解析得到同一个代理()
    {
        using var app = Build();

        var first = app.Container.Resolve<IOrderService>();
        var second = app.Container.Resolve<IOrderService>();

        Assert.Same(first, second);
        Assert.IsAssignableFrom<IOrderService>(first);
        Assert.NotEqual(typeof(OrderService), first.GetType());

        // 底层目标仍是同一个：两次调用产生同样的通知序列。
        WeavingLog.Reset();
        first.Place("A2");
        var single = WeavingLog.Snapshot();
        WeavingLog.Reset();
        second.Place("A3");

        Assert.Equal(single, WeavingLog.Snapshot());
        Assert.Equal(
            ["around-in", "before", "target", "after-returning", "after", "around-out"],
            single);
    }

    [Fact]
    public void 集合注入的元素也是代理()
    {
        using var app = Build();

        var batch = app.Container.Resolve<OrderBatch>();

        Assert.Single(batch.Orders);
        WeavingLog.Reset();
        var result = batch.Orders[0].Place("B1");

        // 走代理才会先记录 around-in，再执行目标。
        Assert.Equal("ok:B1", result);
        Assert.Equal(
            ["around-in", "before", "target", "after-returning", "after", "around-out"],
            WeavingLog.Snapshot());
    }

    [Fact]
    public void 显式关闭AOP时不生成代理()
    {
        WeavingLog.Reset();
        using var app = new SharpBootBuilder()
            .Scan(typeof(AopWeavingTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseProxyFactory(NullProxyFactory.Instance)
            .UseBackend(activator => new AutofacContainerBackend(activator))
            .Build();

        var service = app.Container.Resolve<IOrderService>();
        service.Place("C1");

        Assert.IsType<OrderService>(service);
        Assert.Equal(["target"], WeavingLog.Snapshot());
        Assert.Contains(app.Diagnostics, d => d.Code == DiagnosticCodes.AopDisabled);
    }
}
