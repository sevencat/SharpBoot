using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 门面自带的容器后端：不依赖任何第三方 IoC 容器。
/// </summary>
/// <remarks>
/// <para>
/// 引擎已经承担了扫描、构造器选择、属性/字段/方法注入、AOP 织入与生命周期回调，
/// 后端只剩三件事：登记服务键、按生命周期缓存实例、管作用域释放。
/// 这三件事用框架自己的代码做，比内嵌一个容器更可控，也不再有
/// <c>ExternallyOwned</c>、<c>FactoryID</c> 冲突这类需要逐个对齐的边角行为。
/// </para>
/// <para>
/// 生命周期语义：
/// </para>
/// <list type="bullet">
/// <item><c>Singleton</c>：容器内唯一，首次解析时创建；<c>[PreDestroy]</c> 由引擎统一执行，
/// 本后端只负责调用 <see cref="IDisposable.Dispose"/>。</item>
/// <item><c>Scoped</c>：每个作用域一份，根容器本身也是一个作用域。</item>
/// <item><c>Prototype</c>：每次解析都新建，容器不缓存、也不释放（与 Spring 一致）。</item>
/// </list>
/// </remarks>
public sealed class SharpBootContainerBackend : IContainerBackend
{
    private readonly ContainerRegistry _registry = new();
    private readonly IBeanActivator _activator;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private bool _built;

    /// <summary>创建实例。</summary>
    /// <param name="activator">实例创建器，由引擎提供。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    public SharpBootContainerBackend(IBeanActivator activator, ISharpBootDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(activator);
        _activator = activator;
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// 创建默认后端的工厂，供 <c>SharpBootBuilder</c> 在未显式指定后端时使用。
    /// </summary>
    /// <param name="activator">实例创建器，由引擎提供。</param>
    /// <returns>内置后端。</returns>
    public static IContainerBackend Create(IBeanActivator activator) => new SharpBootContainerBackend(activator);

    /// <inheritdoc />
    public string Name => "SharpBoot";

    /// <inheritdoc />
    public bool SupportsOpenGenerics => true;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">容器已构建后再登记。</exception>
    public void Register(BeanRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ObjectDisposedException.ThrowIf(_built, this);

        if (registration.IsOpenGeneric)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.OpenGenericNotSupported,
                Message = $"{registration.ImplementationType.Name} 是开放泛型注册："
                    + "只做构造器注入，属性注入与 AOP 不生效。需要这些能力时请改为注册闭合类型。",
                Source = registration.ImplementationType,
            });
        }

        _registry.Add(registration);
    }

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key) => _registry.IsRegistered(key);

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return _registry.CountUnnamed(serviceType);
    }

    /// <inheritdoc />
    public IContainer Build()
    {
        ObjectDisposedException.ThrowIf(_built, this);
        _built = true;

        var shared = new ContainerSharedState(_registry, _activator);
        return new BeanContainer(shared, new ScopeState());
    }
}
