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
    {
        try
        {
            return _context.Resolve(key.ServiceType, key.Name, IfUnresolved.Throw);
        }
        catch (ContainerException ex)
        {
            // 注入路径不经过容器视图，因此这里也要翻译异常。
            throw DryIocContainerView.TranslateContainerException(key, ex);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// 语义与容器视图一致：任何解析失败都视为「取不到」并返回 <see langword="null"/>。
    /// 宿主会注册不少「多构造器 + 可选依赖」的框架服务
    /// （例如 DryIoc 抛 <c>UnableToSelectSinglePublicConstructorFromMultiple</c>），
    /// 它们缺依赖时应当被当作可选，而不是让整个宿主启动失败。
    /// </remarks>
    public object? ResolveOptional(ServiceKey key)
    {
        try
        {
            return _context.Resolve(key.ServiceType, key.Name, IfUnresolved.ReturnDefault);
        }
        catch (ContainerException)
        {
            return null;
        }
    }
}
