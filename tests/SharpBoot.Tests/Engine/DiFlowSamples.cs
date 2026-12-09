using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Flow;

/// <summary>流程追踪日志。</summary>
public static class FlowTrace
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

/// <summary>Order=0 的组件的依赖目标。</summary>
[Component]
[Order(0)]
public sealed class FlowFirst
{
    /// <summary>创建实例。</summary>
    public FlowFirst() => FlowTrace.Add("First.ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => FlowTrace.Add("First.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void Cleanup() => FlowTrace.Add("First.PreDestroy");
}

/// <summary>依赖 <see cref="FlowFirst"/> 的组件。</summary>
[Component]
[Order(1)]
public sealed class FlowSecond
{
    /// <summary>创建实例。</summary>
    /// <param name="first">依赖。</param>
    public FlowSecond(FlowFirst first)
    {
        FlowTrace.Add("Second.ctor");
        First = first;
    }

    /// <summary>被注入的依赖。</summary>
    public FlowFirst First { get; }

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => FlowTrace.Add("Second.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void Cleanup() => FlowTrace.Add("Second.PreDestroy");
}

/// <summary>Order=-1，应最先创建。</summary>
[Component]
[Order(-1)]
public sealed class FlowEarliest
{
    /// <summary>创建实例。</summary>
    public FlowEarliest() => FlowTrace.Add("Earliest.ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => FlowTrace.Add("Earliest.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void Cleanup() => FlowTrace.Add("Earliest.PreDestroy");
}

/// <summary>后置处理器 A（Order=1）。</summary>
[Component]
[Order(1)]
public sealed class FlowProcessorA : IBeanPostProcessor
{
    /// <inheritdoc />
    public object? BeforeInitialization(object instance, ServiceKey serviceKey)
    {
        Record("A.Before", instance);
        return null;
    }

    /// <inheritdoc />
    public object? AfterInitialization(object instance, ServiceKey serviceKey)
    {
        Record("A.After", instance);
        return null;
    }

    private static void Record(string step, object instance)
    {
        if (instance is FlowFirst or FlowSecond or FlowEarliest)
        {
            FlowTrace.Add($"{step}({instance.GetType().Name})");
        }
    }
}

/// <summary>后置处理器 B（Order=2，应排在 A 之后）。</summary>
[Component]
[Order(2)]
public sealed class FlowProcessorB : IBeanPostProcessor
{
    /// <inheritdoc />
    public object? BeforeInitialization(object instance, ServiceKey serviceKey)
    {
        Record("B.Before", instance);
        return null;
    }

    /// <inheritdoc />
    public object? AfterInitialization(object instance, ServiceKey serviceKey)
    {
        Record("B.After", instance);
        return null;
    }

    private static void Record(string step, object instance)
    {
        if (instance is FlowFirst or FlowSecond or FlowEarliest)
        {
            FlowTrace.Add($"{step}({instance.GetType().Name})");
        }
    }
}

/// <summary>启动钩子 A。</summary>
[Component]
public sealed class FlowStartA : IOrderedStartable
{
    /// <inheritdoc />
    public int Index => 1;

    /// <inheritdoc />
    public void Start() => FlowTrace.Add("StartA.Start");
}

/// <summary>启动钩子 B。</summary>
[Component]
public sealed class FlowStartB : IOrderedStartable
{
    /// <inheritdoc />
    public int Index => 2;

    /// <inheritdoc />
    public void Start() => FlowTrace.Add("StartB.Start");
}
