using SharpBoot.Abstractions;
using DryIoc;
using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.DryIoc;

/// <summary>
/// DryIoc 后端：把 <see cref="BeanRegistration"/> 映射为 DryIoc 注册。
/// </summary>
/// <remarks>
/// <para>
/// 与 Autofac 后端保持同一套架构：所有实例都通过 <see cref="IBeanActivator"/> 创建，
/// DryIoc 只承担生命周期、服务键与作用域。两份后端实现因此可以对照阅读。
/// </para>
/// <para>
/// DryIoc 以源码形式内嵌（public 类型已为 internal），所以本文件可以直接使用
/// <c>Container</c> / <c>Reuse</c> 等类型，而它们不会出现在公开 API 中。
/// </para>
/// </remarks>
public sealed class DryIocContainerBackend : IContainerBackend
{
    private readonly List<BeanRegistration> _registrations = [];
    private readonly IBeanActivator _activator;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private DryIocRegistryIndex? _index;
    private bool _built;

    /// <summary>创建实例。</summary>
    /// <param name="activator">实例创建器，由引擎提供。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    public DryIocContainerBackend(IBeanActivator activator, ISharpBootDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(activator);
        _activator = activator;
        _diagnostics = diagnostics;
    }

    /// <inheritdoc />
    public string Name => "DryIoc";

    /// <inheritdoc />
    public bool SupportsOpenGenerics => true;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">容器已构建后再登记。</exception>
    public void Register(BeanRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ObjectDisposedException.ThrowIf(_built, this);

        _registrations.Add(registration);

        // 索引在每次新增后失效，Build 时统一重建。
        _index = null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 只反映通过本后端登记过的服务，不查询 DryIoc 注册表。
    /// 这样条件装配在注册阶段就能得到稳定结果，且与容器实现无关。
    /// </remarks>
    public bool IsRegistered(ServiceKey key)
        => (_index ??= new DryIocRegistryIndex(_registrations)).Contains(key);

    /// <inheritdoc />
    /// <remarks>
    /// 按注册条数统计：同一条注册向多个接口暴露时只计一次，便于
    /// <c>@ConditionalOnSingleCandidate</c> 判断「是否存在唯一实现」。
    /// </remarks>
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return (_index ??= new DryIocRegistryIndex(_registrations)).Count(serviceType);
    }

    /// <inheritdoc />
    public IContainer Build()
    {
        ObjectDisposedException.ThrowIf(_built, this);

        var index = _index ??= new DryIocRegistryIndex(_registrations);
        var container = new Container();

        for (var ordinal = 0; ordinal < _registrations.Count; ordinal++)
        {
            var registration = _registrations[ordinal];

            if (registration.IsOpenGeneric)
            {
                RegisterOpenGeneric(container, registration, index, ordinal);
                continue;
            }

            RegisterConcrete(container, registration, index, ordinal);
        }

        _built = true;
        return new DryIocContainerView(container, index, ownsContext: true);
    }

    private void RegisterConcrete(
        IRegistrator registrator,
        BeanRegistration registration,
        DryIocRegistryIndex index,
        int ordinal)
    {
        var captured = registration;
        var reuse = MapReuse(registration.Lifetime);

        var factory = DelegateFactory.Of(
            context =>
            {
                var activation = new DryIocActivationContext(context, index, captured);
                var instance = captured.Factory is not null
                    ? captured.Factory(activation)
                    : _activator.Activate(captured, activation);

                return instance ?? throw new InvalidOperationException(
                    $"注册 {captured} 的创建结果为 null，容器不允许注册 null 实例。");
            },
            reuse);

        foreach (var service in registration.Services)
        {
            registrator.Register(factory, service.ServiceType, service.Name, null, false);
            RegisterCollectionKey(registrator, factory, service, index, ordinal);
        }

        if (registration.IsLazy)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Information,
                Code = DiagnosticCodes.ConditionNotMatched,
                Message = $"{registration} 标记为延迟注册，不参与 eager 实例化。",
                Source = registration.ImplementationType,
            });
        }
    }

    private void RegisterOpenGeneric(
        IRegistrator registrator,
        BeanRegistration registration,
        DryIocRegistryIndex index,
        int ordinal)
    {
        var captured = registration;
        var reuse = MapReuse(registration.Lifetime);

        // 开放泛型在解析时才闭合，而此时拿不到扫描期元数据，无法走激活器。
        // 因此交给 DryIoc 自己构造：构造器注入可用，属性注入与 AOP 不生效。
        var factory = ReflectionFactory.Of(captured.ImplementationType, reuse);

        foreach (var service in registration.Services)
        {
            registrator.Register(factory, service.ServiceType, service.Name, null, false);
            RegisterCollectionKey(registrator, factory, service, index, ordinal);
        }

        _diagnostics?.Write(new SharpBootDiagnostic
        {
            Level = SharpBootDiagnosticLevel.Warning,
            Code = DiagnosticCodes.OpenGenericNotSupported,
            Message = $"{captured.ImplementationType.Name} 是开放泛型注册："
                + "DryIoc 后端只做构造器注入，属性注入与 AOP 不生效。"
                + "需要这些能力时请改为注册闭合类型。",
            Source = captured.ImplementationType,
        });
    }

    /// <summary>为无名服务键补一个集合解析键，供 <c>ResolveAll</c> 只取无名注册。</summary>
    /// <remarks>
    /// DryIoc 的集合包装器会把命名注册一并收进来，而 Autofac 只收无名注册。
    /// 同一个工厂对象再登记一次，单例缓存仍指向同一实例，不会多创建对象。
    /// </remarks>
    private static void RegisterCollectionKey(
        IRegistrator registrator,
        Factory factory,
        ServiceKey service,
        DryIocRegistryIndex index,
        int ordinal)
    {
        if (service.Name is not null)
        {
            return;
        }

        var marker = index.MarkerFor(ordinal, service.ServiceType);
        if (marker is not null)
        {
            registrator.Register(factory, service.ServiceType, marker, null, false);
        }
    }

    private static IReuse MapReuse(BeanLifetime lifetime) => lifetime switch
    {
        BeanLifetime.Singleton => Reuse.Singleton,
        BeanLifetime.Scoped => Reuse.Scoped,
        _ => Reuse.Transient,
    };
}
