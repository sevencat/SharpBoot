using SharpBoot.Abstractions;
using SharpBoot.Metadata;

namespace SharpBoot.Engine;

/// <summary>
/// 注册上下文：把引擎的注册状态暴露给 <see cref="IocModule"/> 与 <c>IImportBeanDefinitionRegistrar</c>。
/// </summary>
/// <remarks>
/// <para>
/// 登记的注册先进入待处理队列，由引擎在合适的阶段统一交给容器后端。
/// 这样模块可以任意调用 <see cref="Add"/>，而不必关心当前处于哪个阶段。
/// </para>
/// <para>
/// <see cref="IsRegistered"/> 同时看到「已交给后端的」与「队列里的」，
/// 因此同一模块内先加后判也不会漏。
/// </para>
/// </remarks>
internal sealed class RegistrationContext : IRegistrationContext
{
    private readonly IBeanRegistry _registry;
    private readonly List<BeanRegistration> _pending = [];
    private readonly List<(object Instance, ServiceKey[] Services)> _instances = [];

    internal RegistrationContext(IBeanRegistry registry)
    {
        _registry = registry;
    }

    /// <summary>待交给后端的注册声明，按登记顺序。</summary>
    internal IReadOnlyList<BeanRegistration> PendingRegistrations => _pending;

    /// <summary>待登记的现成实例。</summary>
    internal IReadOnlyList<(object Instance, ServiceKey[] Services)> PendingInstances => _instances;

    /// <inheritdoc />
    public void Add(BeanRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _pending.Add(registration);
    }

    /// <inheritdoc />
    public void AddInstance(object instance, params ServiceKey[] services)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(services);
        _instances.Add((instance, services));
    }

    /// <summary>清空待处理队列，返回被清空的注册声明。</summary>
    /// <returns>清空前的注册声明。</returns>
    internal IReadOnlyList<BeanRegistration> DrainRegistrations()
    {
        if (_pending.Count == 0)
        {
            return [];
        }

        var drained = _pending.ToArray();
        _pending.Clear();
        return drained;
    }

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key)
        => _registry.IsRegistered(key) || _pending.Any(r => r.Services.Contains(key));

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType)
        => _registry.CountRegistrations(serviceType)
            + _pending.Count(r => r.Services.Any(s => s.ServiceType == serviceType && s.Name is null));
}
