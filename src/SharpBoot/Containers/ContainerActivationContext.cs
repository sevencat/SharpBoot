using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 原生后端的激活上下文：把当前作用域的视图交给激活器。
/// </summary>
internal sealed class ContainerActivationContext : IActivationContext
{
    private readonly BeanContainer _container;
    private readonly IServiceScope? _scope;

    internal ContainerActivationContext(
        BeanContainer container,
        IServiceScope? scope,
        BeanRegistration registration,
        Type implementationType)
    {
        _container = container;
        _scope = scope;
        ImplementationType = implementationType;
        RequestedService = registration.Services.Count > 0 ? registration.Services[0] : default;
    }

    /// <inheritdoc />
    public IContainer Container => _container;

    /// <inheritdoc />
    public IServiceScope? Scope => _scope;

    /// <inheritdoc />
    public Type ImplementationType { get; }

    /// <inheritdoc />
    public ServiceKey RequestedService { get; }

    /// <inheritdoc />
    public object Resolve(ServiceKey key) => _container.Resolve(key);

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key) => _container.ResolveOptional(key);
}
