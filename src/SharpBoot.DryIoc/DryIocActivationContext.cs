using SharpBoot.Abstractions;
using DryIoc;
using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.DryIoc;

/// <summary>
/// DryIoc 激活上下文：把解析能力包装成容器无关的 <see cref="IActivationContext"/>。
/// </summary>
/// <remarks>
/// 与 Autofac 后端不同，DryIoc 的 <see cref="IResolverContext"/> 本身就是长期对象
/// （容器或作用域），不是「单次解析内有效」的临时上下文，因此可以直接持有它，
/// <c>Lazy&lt;T&gt;</c> / <c>ObjectFactory&lt;T&gt;</c> 捕获后仍能正常工作。
/// </remarks>
internal sealed class DryIocActivationContext : IActivationContext
{
    private readonly IResolverContext _context;
    private readonly DryIocRegistryIndex _index;

    internal DryIocActivationContext(
        IResolverContext context,
        DryIocRegistryIndex index,
        BeanRegistration registration)
    {
        _context = context;
        _index = index;
        ImplementationType = registration.ImplementationType;
        RequestedService = registration.Services.Count > 0 ? registration.Services[0] : default;
    }

    /// <inheritdoc />
    public IContainer Container => new DryIocContainerView(_context, _index, ownsContext: false);

    /// <inheritdoc />
    /// <remarks>后端入口本身不区分根容器与子作用域，需要区分时通过 <see cref="Container"/> 自行创建。</remarks>
    public IServiceScope? Scope => null;

    /// <inheritdoc />
    public Type ImplementationType { get; }

    /// <inheritdoc />
    public ServiceKey RequestedService { get; }

    /// <inheritdoc />
    public object Resolve(ServiceKey key)
        => _context.Resolve(key.ServiceType, key.Name, IfUnresolved.Throw);

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
        => _context.Resolve(key.ServiceType, key.Name, IfUnresolved.ReturnDefault);
}
