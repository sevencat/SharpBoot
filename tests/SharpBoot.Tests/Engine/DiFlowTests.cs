using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Engine.Flow;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 完整 DI 流程的规格测试：组件创建、后置处理器、初始化回调、启动钩子与销毁的**相对顺序**。
/// </summary>
/// <remarks>
/// <para>
/// 这些断言锁的是「顺序」，不是「是否执行」——顺序错了往往不报错、只在特定场景暴露
/// （例如依赖未初始化完就被使用）。
/// </para>
/// <para>
/// 两个核心结论：
/// </para>
/// <list type="number">
/// <item><b>单个组件的流程是原子的</b>：ctor → 所有 Before → PostConstruct → 所有 After，
/// 完成后才处理下一个组件。不是「先全部构造、再全部初始化」。</item>
/// <item><b>依赖先完成全流程</b>：被依赖者的 <c>[PostConstruct]</c> 早于依赖者的构造器。</item>
/// </list>
/// </remarks>
public sealed class DiFlowTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Flow";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootApplication Build(string backend)
    {
        FlowTrace.Reset();

        return new SharpBootBuilder()
            .Scan(typeof(DiFlowTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 单个组件的流程是原子的(string backend)
    {
        using var app = Build(backend);

        // Earliest(Order=-1) 完整走完 ctor → A.Before → B.Before → PostConstruct → A.After → B.After，
        // 然后才轮到 First。
        Assert.Equal(
            [
                "Earliest.ctor",
                "A.Before(FlowEarliest)",
                "B.Before(FlowEarliest)",
                "Earliest.PostConstruct",
                "A.After(FlowEarliest)",
                "B.After(FlowEarliest)",

                "First.ctor",
                "A.Before(FlowFirst)",
                "B.Before(FlowFirst)",
                "First.PostConstruct",
                "A.After(FlowFirst)",
                "B.After(FlowFirst)",
            ],
            FlowTrace.Snapshot().Take(12));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 依赖的初始化早于依赖者的构造(string backend)
    {
        using var app = Build(backend);

        var trace = FlowTrace.Snapshot().ToList();

        // Second 依赖 First，因此 First.PostConstruct 必须先于 Second.ctor。
        Assert.True(
            trace.IndexOf("First.PostConstruct") < trace.IndexOf("Second.ctor"),
            "被依赖者应完成初始化后再构造依赖者：" + string.Join(" -> ", trace));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 多个后置处理器按Order顺序执行(string backend)
    {
        using var app = Build(backend);

        var trace = FlowTrace.Snapshot().ToList();
        var beforeFirst = trace.IndexOf("A.Before(FlowEarliest)");
        var beforeSecond = trace.IndexOf("B.Before(FlowEarliest)");
        var afterFirst = trace.IndexOf("A.After(FlowEarliest)");
        var afterSecond = trace.IndexOf("B.After(FlowEarliest)");

        Assert.True(beforeFirst < beforeSecond, "Before 应按 Order 升序");
        Assert.True(afterFirst < afterSecond, "After 应按 Order 升序");

        // 全部 Before 都在 PostConstruct 之前，全部 After 都在之后。
        var postConstruct = trace.IndexOf("Earliest.PostConstruct");
        Assert.True(beforeSecond < postConstruct, "所有 Before 应早于 PostConstruct");
        Assert.True(postConstruct < afterFirst, "所有 After 应晚于 PostConstruct");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 启动钩子在全部预实例化之后执行(string backend)
    {
        using var app = Build(backend);

        var trace = FlowTrace.Snapshot().ToList();

        // 最后一个初始化回调之后才是启动钩子，且按 Index 升序。
        var lastInit = trace.FindLastIndex(static entry => entry.Contains("PostConstruct", StringComparison.Ordinal));
        var startA = trace.IndexOf("StartA.Start");
        var startB = trace.IndexOf("StartB.Start");

        Assert.True(lastInit < startA, "启动钩子应在所有初始化之后");
        Assert.True(startA < startB, "启动钩子应按 Index 升序");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 单例销毁按创建顺序逆序(string backend)
    {
        var app = Build(backend);
        var created = FlowTrace.Snapshot()
            .Where(static entry => entry.EndsWith(".ctor", StringComparison.Ordinal))
            .Select(static entry => entry[..^".ctor".Length])
            .ToList();

        FlowTrace.Reset();
        app.Dispose();

        var destroyed = FlowTrace.Snapshot()
            .Where(static entry => entry.EndsWith(".PreDestroy", StringComparison.Ordinal))
            .Select(static entry => entry[..^".PreDestroy".Length])
            .ToList();

        // 逆序：最后创建的最先销毁。
        created.Reverse();
        Assert.Equal(created, destroyed);
    }
}
