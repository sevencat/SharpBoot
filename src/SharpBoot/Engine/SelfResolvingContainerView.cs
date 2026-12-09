using SharpBoot.Abstractions;

namespace SharpBoot.Engine;

/// <summary>
/// 容器自解析装饰器：让 <see cref="IContainer"/> 与 <see cref="IServiceScope"/> 可以被解析。
/// </summary>
/// <remarks>
/// <para>
/// 这两个类型是「容器自身」，无法像普通服务那样注册到后端：它们必须先于容器存在，
/// 注册进后端只会造成循环；且不同后端对「根容器算不算一个作用域」处理不同
/// （DryIoc 的 Scoped 在根容器上会直接抛 <c>NoCurrentScope</c>）。
/// </para>
/// <para>
/// 因此改为在视图层短路：返回当前视图本身，语义等价于 Autofac 的
/// <c>ILifetimeScope</c> 可注入、Spring 的 <c>ApplicationContext</c> 可注入。
/// 注入路径（构造器/属性/方法）由 <see cref="DefaultBeanActivator"/> 直接处理，
/// 应用层 <c>Resolve</c> 由本装饰器处理，两处返回同一份视图。
/// </para>
/// </remarks>
internal sealed class SelfResolvingContainerView : IContainer
{
    private readonly IContainer _inner;

    internal SelfResolvingContainerView(IContainer inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public object Resolve(ServiceKey key)
    {
        if (TryResolveSelf(key, out var self))
        {
            return self;
        }

        return _inner.Resolve(key);
    }

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
        => TryResolveSelf(key, out var self) ? self : _inner.ResolveOptional(key);

    /// <inheritdoc />
    public object? ResolveOptionalByName(string name) => _inner.ResolveOptionalByName(name);

    /// <inheritdoc />
    /// <remarks>集合语义不扩展到容器自身：<c>IEnumerable&lt;IContainer&gt;</c> 不是有意义的用法。</remarks>
    public IReadOnlyList<object> ResolveAll(Type serviceType) => _inner.ResolveAll(serviceType);

    /// <inheritdoc />
    /// <remarks>同样不把容器自身放进「名称 → 实例」映射。</remarks>
    public IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType)
        => _inner.ResolveAllNamed(serviceType);

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key)
        => key.Name is null && IsSelfType(key.ServiceType) || _inner.IsRegistered(key);

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType)
        => serviceType == typeof(IContainer) || serviceType == typeof(IServiceScope)
            ? 1
            : _inner.CountRegistrations(serviceType);

    /// <inheritdoc />
    public IServiceScope CreateScope() => new SelfResolvingScope(_inner.CreateScope());

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    private bool TryResolveSelf(ServiceKey key, out object instance)
    {
        // 带名称的键不是自解析：用户可能自己注册了 [Qualifier] IContainer。
        if (key.Name is null)
        {
            if (key.ServiceType == typeof(IContainer))
            {
                instance = this;
                return true;
            }

            if (key.ServiceType == typeof(IServiceScope))
            {
                instance = CurrentScopeWrapper.For(this);
                return true;
            }
        }

        instance = null!;
        return false;
    }

    private static bool IsSelfType(Type type) => type == typeof(IContainer) || type == typeof(IServiceScope);

    /// <summary>作用域级装饰器：作用域内同样可以解析到自身。</summary>
    private sealed class SelfResolvingScope : IServiceScope
    {
        private readonly IServiceScope _inner;
        private readonly SelfResolvingContainerView _view;

        internal SelfResolvingScope(IServiceScope inner)
        {
            _inner = inner;
            _view = new SelfResolvingContainerView(inner.Services);
        }

        public IContainer Services => _view;

        public void Dispose() => _inner.Dispose();

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }
}

/// <summary>
/// 把「当前容器视图」包装成 <see cref="IServiceScope"/> 供注入使用。
/// </summary>
/// <remarks>
/// <b>不拥有</b>底层作用域：释放包装不会释放真正的容器或作用域，
/// 否则一个 Bean 里的 <c>using</c> 就能把整个应用的作用域拆掉。
/// 需要新建作用域时请调用 <see cref="IContainer.CreateScope"/>。
/// </remarks>
internal sealed class CurrentScopeWrapper : IServiceScope
{
    private CurrentScopeWrapper(IContainer services) => Services = services;

    /// <inheritdoc />
    public IContainer Services { get; }

    /// <summary>创建包装。</summary>
    /// <param name="services">当前容器视图。</param>
    /// <returns>不拥有作用域的包装。</returns>
    internal static IServiceScope For(IContainer services) => new CurrentScopeWrapper(services);

    /// <inheritdoc />
    /// <remarks>刻意不做任何事，见类型注释。</remarks>
    public void Dispose()
    {
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => default;
}
