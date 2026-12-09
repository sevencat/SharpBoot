using Autofac;
using SharpBoot.Abstractions;
using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.Autofac;

/// <summary>
/// Autofac 激活上下文：把 Autofac 的解析能力包装成容器无关的 <see cref="IActivationContext"/>。
/// </summary>
/// <remarks>
/// 刻意持有 <see cref="ILifetimeScope"/> 而不是 lambda 提供的 <see cref="IComponentContext"/>：
/// 后者只在单次解析内有效，一旦被 <c>Lazy&lt;T&gt;</c> / <c>ObjectFactory&lt;T&gt;</c> 捕获，
/// 延迟访问时会抛 <see cref="ObjectDisposedException"/>。
/// </remarks>
internal sealed class AutofacActivationContext : IActivationContext
{
    private readonly ILifetimeScope _scope;

    internal AutofacActivationContext(ILifetimeScope scope, BeanRegistration registration)
    {
        _scope = scope;
        ImplementationType = registration.ImplementationType;
        RequestedService = registration.Services.Count > 0 ? registration.Services[0] : default;
    }

    /// <inheritdoc />
    public IContainer Container => new AutofacContainerView(_scope, ownsScope: false);

    /// <inheritdoc />
    /// <remarks>
    /// 后端的解析入口本身不区分根容器与子作用域，需要区分时请通过 <see cref="Container"/> 自行创建。
    /// </remarks>
    public IServiceScope? Scope => null;

    /// <inheritdoc />
    public Type ImplementationType { get; }

    /// <inheritdoc />
    public ServiceKey RequestedService { get; }

    /// <inheritdoc />
    public object Resolve(ServiceKey key)
        => key.Name is null
            ? _scope.Resolve(key.ServiceType)
            : _scope.ResolveKeyed(key.Name, key.ServiceType);

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
    {
        if (key.Name is null)
        {
            return _scope.TryResolve(key.ServiceType, out var instance) ? instance : null;
        }

        return _scope.TryResolveKeyed(key.Name, key.ServiceType, out var keyed) ? keyed : null;
    }
}
