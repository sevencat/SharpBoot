using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.SelfScope;

/// <summary>记录构造与回调次数。</summary>
public static class LifecycleLog
{
    private static readonly List<string> Entries = [];

    /// <summary>追加记录。</summary>
    /// <param name="entry">内容。</param>
    public static void Add(string entry)
    {
        lock (Entries)
        {
            Entries.Add(entry);
        }
    }

    /// <summary>取快照。</summary>
    /// <returns>记录列表。</returns>
    public static IReadOnlyList<string> Snapshot()
    {
        lock (Entries)
        {
            return [.. Entries];
        }
    }

    /// <summary>清空。</summary>
    public static void Reset()
    {
        lock (Entries)
        {
            Entries.Clear();
        }
    }
}

/// <summary>被动态解析的目标。</summary>
public interface ITarget
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>目标实现。</summary>
[Component]
public sealed class Target : ITarget
{
    /// <inheritdoc />
    public string Id => "target";
}

/// <summary>注入容器自身的组件。</summary>
[Component]
public sealed class ContainerAware
{
    /// <summary>创建实例。</summary>
    /// <param name="container">容器。</param>
    public ContainerAware(IContainer container) => Container = container;

    /// <summary>注入到的容器。</summary>
    public IContainer Container { get; }
}

/// <summary>尝试注入作用域的组件。</summary>
/// <remarks>
/// 刻意声明为 Scoped：单例在根容器创建，它的「当前作用域」就是根容器，
/// 拿到根视图后无法解析 Scoped 依赖（这是刻意的拦截）。
/// </remarks>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class ScopeAware
{
    /// <summary>创建实例。</summary>
    /// <param name="scope">当前作用域。</param>
    public ScopeAware(IServiceScope scope) => Scope = scope;

    /// <summary>注入到的作用域。</summary>
    public IServiceScope Scope { get; }
}

/// <summary>Scoped 组件。</summary>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class ScopedThing : IDisposable
{
    /// <summary>创建实例。</summary>
    public ScopedThing() => LifecycleLog.Add("scoped-ctor");

    /// <summary>是否已释放。</summary>
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}

/// <summary>依赖 Scoped 的单例——典型的捕获错误。</summary>
[Component]
[Lazy]
public sealed class SingletonNeedsScoped
{
    /// <summary>创建实例。</summary>
    /// <param name="scoped">Scoped 依赖。</param>
    public SingletonNeedsScoped(ScopedThing scoped) => Scoped = scoped;

    /// <summary>Scoped 依赖。</summary>
    public ScopedThing Scoped { get; }
}

/// <summary>懒加载且带后置回调。</summary>
[Component]
[Lazy]
public sealed class LazyWithInit
{
    /// <summary>创建实例。</summary>
    public LazyWithInit() => LifecycleLog.Add("ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => LifecycleLog.Add("PostConstruct");
}

/// <summary>需要立刻创建的单例。</summary>
[Component]
public sealed class EagerWithInit
{
    /// <summary>创建实例。</summary>
    public EagerWithInit() => LifecycleLog.Add("eager-ctor");

    /// <summary>后置回调。</summary>
    [PostConstruct]
    public void Init() => LifecycleLog.Add("eager-PostConstruct");
}
