using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Samples;

/// <summary>记录生命周期回调的调用顺序。</summary>
[Component]
public sealed class LifecycleLog
{
    private readonly List<string> _entries = [];
    private readonly object _gate = new();

    /// <summary>追加一条记录。</summary>
    /// <param name="entry">记录内容。</param>
    public void Add(string entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    /// <summary>当前记录，按发生顺序。</summary>
    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>清空记录。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }
}

/// <summary>完整生命周期回调的组件。</summary>
[Component(Lifetime = BeanLifetime.Singleton, InitMethod = nameof(OnInit),
    DestroyMethod = nameof(OnDestroy))]
public sealed class LifecycleBean
{
    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public LifecycleBean(LifecycleLog log)
    {
        Log = log;
        log.Add($"{nameof(LifecycleBean)}.ctor");
    }

    /// <summary>共享日志。</summary>
    public LifecycleLog Log { get; }

    /// <summary>依赖注入完成后调用。</summary>
    [PostConstruct]
    public void OnPostConstruct() => Log.Add($"{nameof(LifecycleBean)}.PostConstruct");

    /// <summary>InitMethod 指定的方法。</summary>
    public void OnInit() => Log.Add($"{nameof(LifecycleBean)}.InitMethod");

    /// <summary>DestroyMethod 指定的方法。</summary>
    public void OnDestroy() => Log.Add($"{nameof(LifecycleBean)}.DestroyMethod");

    /// <summary>释放前调用。</summary>
    [PreDestroy]
    public void OnPreDestroy() => Log.Add($"{nameof(LifecycleBean)}.PreDestroy");
}

/// <summary>异步初始化回调的组件。</summary>
[Component]
public sealed class AsyncLifecycleBean
{
    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public AsyncLifecycleBean(LifecycleLog log)
    {
        Log = log;
    }

    /// <summary>共享日志。</summary>
    public LifecycleLog Log { get; }

    /// <summary>异步初始化。</summary>
    /// <returns>任务。</returns>
    [PostConstruct]
    public async Task OnPostConstructAsync()
    {
        await Task.Yield();
        Log.Add($"{nameof(AsyncLifecycleBean)}.PostConstruct");
    }
}

/// <summary>延迟创建的组件，不应参与预实例化。</summary>
[Component]
[Lazy]
public sealed class LazyEagerProbe
{
    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public LazyEagerProbe(LifecycleLog log)
    {
        log.Add($"{nameof(LazyEagerProbe)}.ctor");
    }
}

/// <summary>非延迟的预实例化探针。</summary>
[Component]
public sealed class EagerProbe
{
    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public EagerProbe(LifecycleLog log)
    {
        log.Add($"{nameof(EagerProbe)}.ctor");
    }
}

/// <summary>原型作用域的组件，不参与预实例化。</summary>
[Component]
[Scope(BeanLifetime.Prototype)]
public sealed class PrototypeProbe
{
    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public PrototypeProbe(LifecycleLog log)
    {
        log.Add($"{nameof(PrototypeProbe)}.ctor");
    }
}

/// <summary>记录被后置处理器改写情况的组件。</summary>
[Component]
public sealed class PostProcessedBean
{
    /// <summary>创建实例。</summary>
    public PostProcessedBean()
    {
    }

    /// <summary>由后置处理器设置的标记。</summary>
    public string? Mark { get; set; }
}

/// <summary>把 <see cref="PostProcessedBean"/> 的标记改写的后置处理器。</summary>
[Component]
public sealed class MarkingPostProcessor : IBeanPostProcessor
{
    /// <summary>是否被调用过。</summary>
    public static bool WasCalled { get; private set; }

    /// <inheritdoc />
    public object? BeforeInitialization(object instance, ServiceKey serviceKey)
        => instance;

    /// <inheritdoc />
    public object? AfterInitialization(object instance, ServiceKey serviceKey)
    {
        if (instance is PostProcessedBean bean)
        {
            WasCalled = true;
            bean.Mark = "processed";
        }

        return instance;
    }
}

/// <summary>按 Index 排序的启动钩子。</summary>
[Component]
public sealed class SecondStartable : IOrderedStartable
{
    private readonly LifecycleLog _log;

    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public SecondStartable(LifecycleLog log) => _log = log;

    /// <inheritdoc />
    public int Index => 200;

    /// <inheritdoc />
    public void Start() => _log.Add("startable.second");
}

/// <summary>Index 更小的启动钩子，应更早执行。</summary>
[Component]
public sealed class FirstStartable : IOrderedStartable
{
    private readonly LifecycleLog _log;

    /// <summary>创建实例。</summary>
    /// <param name="log">共享日志。</param>
    public FirstStartable(LifecycleLog log) => _log = log;

    /// <inheritdoc />
    public int Index => 100;

    /// <inheritdoc />
    public void Start() => _log.Add("startable.first");
}

/// <summary>声明依赖的组件，依赖不存在的类型。</summary>
[Component]
[DependsOn(typeof(IComparable))]
public sealed class DependsOnMissing
{
}
