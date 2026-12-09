namespace SharpBoot.DryIoc;

/// <summary>
/// 一条注册的实例缓存：单例一份，Scoped 按作用域一份（根作用域也算一个作用域）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用 DryIoc 的 <c>Reuse</c></b>：本框架的一条注册会向多个服务键暴露
/// （无名键、名称键、内部集合键）。若把这些键都指向同一个 <c>Factory</c> 对象，
/// DryIoc 会用同一个 FactoryID 向 SingletonScope 写入两次，解析时抛
/// <c>An item with the same key has already been added</c>——真实 ASP.NET Core 宿主注册
/// Options 配置器时必现。
/// </para>
/// <para>
/// 若改成「每个服务键一个独立 factory」，DryIoc 又会为每个键各建一份实例，
/// 破坏「同一 Bean 无论从哪个键取都是同一个实例」的语义，
/// 进而让 <c>IOptions&lt;T&gt;</c> 这类单例被创建多次、配置器重复执行而崩溃。
/// </para>
/// <para>
/// 因此这里自己缓存：所有服务键共享同一个 <see cref="DryIocInstanceStore"/>，
/// 实例唯一性由本类保证，DryIoc 侧一律用 <c>Reuse.Transient</c> 只做「取用」。
/// 代价是释放也要自己做，见 <see cref="ReleaseScope"/> 与 <see cref="ReleaseAll"/>。
/// </para>
/// </remarks>
internal sealed class DryIocInstanceStore
{
    private static readonly object RootScopeKey = new();

    private readonly Dictionary<object, object> _scoped = new(ReferenceEqualityComparer.Instance);
    private readonly object _lock = new();
    private object? _singleton;
    private bool _hasSingleton;

    /// <summary>取实例，不存在时创建。</summary>
    /// <param name="scope">当前作用域；<see langword="null"/> 表示根容器。</param>
    /// <param name="lifetime">生命周期。</param>
    /// <param name="create">创建委托。</param>
    /// <returns>实例。</returns>
    /// <remarks>
    /// <para>
    /// <b>原型不缓存</b>：每次解析都调用 <paramref name="create"/>，与 <c>BeanLifetime.Prototype</c> 语义一致。
    /// </para>
    /// <para>
    /// 创建失败不缓存：否则一次瞬时失败（如缺少配置）会让该 Bean 永远拿不到实例。
    /// </para>
    /// </remarks>
    internal object Get(object? scope, Abstractions.BeanLifetime lifetime, Func<object> create)
    {
        if (lifetime == Abstractions.BeanLifetime.Prototype)
        {
            return create();
        }

        if (lifetime == Abstractions.BeanLifetime.Singleton)
        {
            lock (_lock)
            {
                if (!_hasSingleton)
                {
                    var created = create();
                    _singleton = created;
                    _hasSingleton = true;
                }

                return _singleton!;
            }
        }

        var key = scope ?? RootScopeKey;
        lock (_lock)
        {
            if (!_scoped.TryGetValue(key, out var instance))
            {
                instance = create();
                _scoped[key] = instance;
            }

            return instance;
        }
    }

    /// <summary>释放某个作用域上的实例（并 dispose 可释放对象）。</summary>
    /// <param name="scope">作用域；<see langword="null"/> 表示根容器。</param>
    internal void ReleaseScope(object? scope)
    {
        var key = scope ?? RootScopeKey;

        List<object> released;
        lock (_lock)
        {
            if (!_scoped.Remove(key, out var instance))
            {
                return;
            }

            released = [instance];
        }

        DisposeAll(released);
    }

    /// <summary>释放全部缓存：先释放各作用域，再释放单例。</summary>
    internal void ReleaseAll()
    {
        List<object> released;
        lock (_lock)
        {
            released = [.. _scoped.Values];
            _scoped.Clear();

            if (_hasSingleton)
            {
                released.Add(_singleton!);
                _singleton = null;
                _hasSingleton = false;
            }
        }

        // 逆序释放：后创建的先释放。
        released.Reverse();
        DisposeAll(released);
    }

    private static void DisposeAll(List<object> instances)
    {
        foreach (var instance in instances)
        {
            try
            {
                // 异步释放无法在同步路径等待，这里只处理同步接口；
                // 异步资源应由 [PreDestroy] 回调负责。
                (instance as IDisposable)?.Dispose();
            }
            catch (Exception)
            {
                // 单个实例释放失败不中断其它释放。
            }
        }
    }
}
