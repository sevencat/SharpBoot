using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Backend;

namespace SharpBoot.Tests.Engine.Ordering;

/// <summary>创建顺序日志。</summary>
public static class OrderTrace
{
    private static readonly List<string> Items = [];

    /// <summary>追加记录。</summary>
    /// <param name="item">内容。</param>
    public static void Add(string item)
    {
        lock (Items)
        {
            Items.Add(item);
        }
    }

    /// <summary>取快照。</summary>
    /// <returns>记录列表。</returns>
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

/// <summary><c>[Order(10)]</c> 的组件。</summary>
[Component]
[Order(10)]
public sealed class OrderedTen
{
    /// <summary>创建实例。</summary>
    public OrderedTen() => OrderTrace.Add("OrderedTen");
}

/// <summary><c>[Order(1)]</c> 的组件。</summary>
[Component]
[Order(1)]
public sealed class OrderedOne
{
    /// <summary>创建实例。</summary>
    public OrderedOne() => OrderTrace.Add("OrderedOne");
}

/// <summary>未标注 <c>[Order]</c>，按元数据标记排在最前。</summary>
[Component]
public sealed class OrderedDefaultFirst
{
    /// <summary>创建实例。</summary>
    public OrderedDefaultFirst() => OrderTrace.Add("OrderedDefaultFirst");
}

/// <summary><c>[Order(1)]</c> 但依赖 <c>[Order(99)]</c> 的组件。</summary>
[Component]
[Order(1)]
public sealed class SmallOrderDependsOnBig
{
    /// <summary>创建实例。</summary>
    /// <param name="big">被依赖者。</param>
    public SmallOrderDependsOnBig(OrderedNinetyNine big)
        => OrderTrace.Add("SmallOrderDependsOnBig");
}

/// <summary><c>[Order(99)]</c> 的被依赖组件。</summary>
[Component]
[Order(99)]
public sealed class OrderedNinetyNine
{
    /// <summary>创建实例。</summary>
    public OrderedNinetyNine() => OrderTrace.Add("OrderedNinetyNine");
}

/// <summary><c>[Order]</c> 对创建顺序的影响。</summary>
public sealed class OrderAttributeTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Ordering";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootApplication Build(string backend)
    {
        OrderTrace.Reset();

        return new SharpBootBuilder()
            .Scan(typeof(OrderAttributeTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Order决定尝试顺序_依赖强行插队(string backend)
    {
        using var app = Build(backend);

        // 实测顺序：无标注（Order=0）→ Order=1 → 处理 Order=1 的依赖型组件时
        // 先把它的依赖（Order=99）建出来，再建它自己 → 最后才轮到 Order=10。
        Assert.Equal(
            ["OrderedDefaultFirst", "OrderedOne", "OrderedNinetyNine", "SmallOrderDependsOnBig", "OrderedTen"],
            OrderTrace.Snapshot());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 依赖优先于Order(string backend)
    {
        using var app = Build(backend);

        var trace = OrderTrace.Snapshot();

        // SmallOrderDependsOnBig 的 Order=1 比 OrderedNinetyNine 的 99 更小，
        // 但它依赖后者，因此被依赖者必须先创建——依赖关系覆盖 Order。
        Assert.True(
            trace.ToList().IndexOf("OrderedNinetyNine") < trace.ToList().IndexOf("SmallOrderDependsOnBig"),
            "被依赖者应先于依赖者创建：" + string.Join(" -> ", trace));
    }
}
