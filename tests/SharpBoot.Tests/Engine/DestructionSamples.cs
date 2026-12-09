using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Destruction;

/// <summary>销毁顺序记录。</summary>
public static class DestroyTrace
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

/// <summary>带生命周期回调的 Scoped 组件。</summary>
[Component(DestroyMethod = nameof(Stop))]
[Scope(BeanLifetime.Scoped)]
public sealed class ScopedLifecycleBean : IDisposable
{
    /// <summary>创建实例。</summary>
    public ScopedLifecycleBean() => DestroyTrace.Add("Scoped.ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => DestroyTrace.Add("Scoped.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void BeforeDestroy() => DestroyTrace.Add("Scoped.PreDestroy");

    /// <summary>销毁方法。</summary>
    public void Stop() => DestroyTrace.Add("Scoped.DestroyMethod");

    /// <inheritdoc />
    public void Dispose() => DestroyTrace.Add("Scoped.Dispose");
}

/// <summary>带 <c>DestroyMethod</c> 的 Scoped 组件。</summary>
[Component(InitMethod = nameof(Start), DestroyMethod = nameof(Stop))]
[Scope(BeanLifetime.Scoped)]
public sealed class ScopedNamedLifecycleBean
{
    /// <summary>初始化方法。</summary>
    public void Start() => DestroyTrace.Add("Named.Start");

    /// <summary>销毁方法。</summary>
    public void Stop() => DestroyTrace.Add("Named.Stop");
}

/// <summary>带生命周期回调的原型组件。</summary>
[Component]
[Scope(BeanLifetime.Prototype)]
public sealed class PrototypeLifecycleBean : IDisposable
{
    /// <summary>创建实例。</summary>
    public PrototypeLifecycleBean() => DestroyTrace.Add("Prototype.ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => DestroyTrace.Add("Prototype.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void BeforeDestroy() => DestroyTrace.Add("Prototype.PreDestroy");

    /// <inheritdoc />
    public void Dispose() => DestroyTrace.Add("Prototype.Dispose");
}

/// <summary>带生命周期回调的单例，用于确认行为未被破坏。</summary>
[Component]
public sealed class SingletonLifecycleBean : IDisposable
{
    /// <summary>创建实例。</summary>
    public SingletonLifecycleBean() => DestroyTrace.Add("Singleton.ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => DestroyTrace.Add("Singleton.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void BeforeDestroy() => DestroyTrace.Add("Singleton.PreDestroy");

    /// <inheritdoc />
    public void Dispose() => DestroyTrace.Add("Singleton.Dispose");
}
