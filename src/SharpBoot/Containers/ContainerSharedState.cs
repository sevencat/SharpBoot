using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 原生后端的所有「根级」状态：注册表、单例缓存与创建器。
/// </summary>
/// <remarks>
/// 由根容器与它派生的每个子作用域共享。单例缓存放在这里而不是 <see cref="ScopeState"/>，
/// 是因为单例的存活期与作用域无关。
/// </remarks>
internal sealed class ContainerSharedState
{
    private readonly Dictionary<InstanceKey, object> _singletons = [];
    private readonly List<(object Instance, BeanRegistration Registration)> _singletonOrder = [];
    private readonly object _sync = new();

    internal ContainerSharedState(ContainerRegistry registry, IBeanActivator activator)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(activator);

        Registry = registry;
        Activator = activator;
        Releaser = activator as IBeanReleaser;
    }

    /// <summary>注册表。</summary>
    internal ContainerRegistry Registry { get; }

    /// <summary>实例创建器。</summary>
    internal IBeanActivator Activator { get; }

    /// <summary>注解回调执行器；激活器未实现 <see cref="IBeanReleaser"/> 时为 <see langword="null"/>。</summary>
    internal IBeanReleaser? Releaser { get; }

    /// <summary>取单例，不存在时创建。</summary>
    /// <param name="key">实例标识。</param>
    /// <param name="registration">注册声明。</param>
    /// <param name="factory">创建委托。</param>
    /// <returns>实例。</returns>
    internal object GetOrAddSingleton(InstanceKey key, BeanRegistration registration, Func<object> factory)
    {
        lock (_sync)
        {
            if (_singletons.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var created = factory();
            _singletons[key] = created;
            _singletonOrder.Add((created, registration));
            return created;
        }
    }

    /// <summary>
    /// 释放全部单例：逆序调用 <see cref="IDisposable.Dispose"/>。
    /// </summary>
    /// <remarks>
    /// <b>不执行注解回调</b>：单例的 <c>[PreDestroy]</c> / <c>DestroyMethod</c> 由引擎在
    /// <c>SharpBootApplication.Dispose</c> 里统一按逆序执行（早于这里）。两边都做会重复触发。
    /// </remarks>
    internal void ReleaseSingletons()
    {
        List<(object Instance, BeanRegistration Registration)> snapshot;
        lock (_sync)
        {
            snapshot = [.. _singletonOrder];
            _singletonOrder.Clear();
            _singletons.Clear();
        }

        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            try
            {
                (snapshot[i].Instance as IDisposable)?.Dispose();
            }
            catch (Exception)
            {
                // 单个实例释放失败不中断其它释放。
            }
        }
    }
}
