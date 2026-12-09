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
    private readonly List<DryIocInstanceStore> _singletonStores = [];
    private readonly List<ScopedReleaseHandle> _rootScopedHandles = [];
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
        return new DryIocContainerView(
            container,
            index,
            ownsContext: true,
            releaseSingletons: () =>
            {
                // 逆序释放：后创建的先释放。
                for (var i = _singletonStores.Count - 1; i >= 0; i--)
                {
                    _singletonStores[i].ReleaseAll();
                }

                // 根作用域上的 Scoped 实例也随容器释放。
                // 单例先于它们释放：单例可能依赖根作用域的 Scoped，依赖方应先销毁。
                for (var i = _rootScopedHandles.Count - 1; i >= 0; i--)
                {
                    _rootScopedHandles[i].Dispose();
                }
            });
    }

    private void RegisterConcrete(
        IRegistrator registrator,
        BeanRegistration registration,
        DryIocRegistryIndex index,
        int ordinal)
    {
        var releaser = _activator as IBeanReleaser;
        var lifetime = registration.Lifetime;
        var store = new DryIocInstanceStore();

        if (lifetime == BeanLifetime.Singleton)
        {
            _singletonStores.Add(store);
        }

        object Create(IResolverContext context)
        {
            var activation = new DryIocActivationContext(context, index, registration);
            var instance = registration.Factory is not null
                ? registration.Factory(activation)
                : _activator.Activate(registration, activation);

            var created = instance ?? throw new InvalidOperationException(
                $"注册 {registration} 的创建结果为 null，容器不允许注册 null 实例。");

            // Scoped 实例的释放挂到作用域上：
            // 1) 先执行注解回调（[PreDestroy] → DestroyMethod），这需要 IBeanReleaser；
            // 2) 再从 store 移除并 dispose IDisposable —— 这一步无论如何都要做，
            //    否则自定义激活器（未实现 IBeanReleaser）时实例会泄漏。
            // 根容器也是一个作用域（CurrentScope 为 null），此时挂到容器级的句柄列表，
            // 由 DryIocContainerView.Dispose 统一触发。
            if (lifetime == BeanLifetime.Scoped)
            {
                var handle = new ScopedReleaseHandle(
                    created, registration, releaser, store, context.CurrentScope);

                if (context.CurrentScope is { } scope)
                {
                    scope.TrackDisposable(handle, ScopedReleaseHandle.NextOrder());
                }
                else
                {
                    lock (_rootScopedHandles)
                    {
                        _rootScopedHandles.Add(handle);
                    }
                }
            }

            return created;
        }

        foreach (var service in registration.Services)
        {
            // 真实服务键（无名键或名称键）。
            RegisterServiceKey(registrator, registration, service, service.Name, store, lifetime, Create);

            // 内部实例槽：让 ResolveAll 只取无名注册，且不影响 DryIoc 原生集合解析。
            // 槽的类型是 InstanceSlot<T>，因此 IEnumerable<T> 看不到它（见 InstanceSlot 说明）。
            if (service.Name is null
                && index.MarkerFor(ordinal, service.ServiceType) is { } marker)
            {
                var slotType = typeof(InstanceSlot<>).MakeGenericType(service.ServiceType);
                RegisterServiceKey(registrator, registration, slotType, marker, store, lifetime, Create);
            }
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

    /// <summary>登记单个服务键（每键一个独立 factory，实例由 store 统一缓存）。</summary>
    /// <param name="registrator">注册器。</param>
    /// <param name="registration">注册声明。</param>
    /// <param name="service">服务键。</param>
    /// <param name="key">实际登记用的键（名称或内部标记）。</param>
    /// <param name="store">该注册的实例缓存。</param>
    /// <param name="lifetime">生命周期。</param>
    /// <param name="create">创建委托。</param>
    /// <remarks>
    /// DryIoc 以 FactoryID 作为 SingletonScope 的缓存键，同一 factory 对象登记到多个键
    /// 会在解析时抛 <c>An item with the same key has already been added</c>
    /// （真实 ASP.NET Core 宿主注册 Options 配置器时必现）。因此每个键都新建 factory，
    /// 用 <c>Reuse.Transient</c> 只为取用，实例唯一性由 <paramref name="store"/> 保证。
    /// </remarks>
    private static void RegisterServiceKey(
        IRegistrator registrator,
        BeanRegistration registration,
        ServiceKey service,
        object? key,
        DryIocInstanceStore store,
        BeanLifetime lifetime,
        Func<IResolverContext, object> create)
        => RegisterServiceKey(
            registrator, registration, service.ServiceType, key, store, lifetime, create);

    /// <summary>按指定服务类型登记一个键。</summary>
    /// <param name="registrator">注册器。</param>
    /// <param name="registration">注册声明。</param>
    /// <param name="serviceType">登记用的服务类型（真实类型或内部实例槽）。</param>
    /// <param name="key">键。</param>
    /// <param name="store">实例缓存。</param>
    /// <param name="lifetime">生命周期。</param>
    /// <param name="create">创建委托。</param>
    private static void RegisterServiceKey(
        IRegistrator registrator,
        BeanRegistration registration,
        Type serviceType,
        object? key,
        DryIocInstanceStore store,
        BeanLifetime lifetime,
        Func<IResolverContext, object> create)
    {
        var factory = DelegateFactory.Of(
            context => store.Get(context.CurrentScope, lifetime, () => create(context)),
            Reuse.Transient);

        registrator.Register(factory, serviceType, key, null, false);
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
        //
        // 必须显式给出 Made.FactoryMethod，否则 DryIoc 在**注册时**就会校验
        // 「实现类型是否只有一个公开构造器」，遇到 OptionsFactory<> 这类多构造器类型直接抛
        // UnableToSelectSinglePublicConstructorFromMultiple —— 宿主会注册大量这类框架服务，
        // 注册期就失败会让整个宿主起不来。
        // 指定 ConstructorWithResolvableArguments 后 DryIoc 会在解析时按「可解析参数最多」挑选。
        var made = Made.Of(FactoryMethod.ConstructorWithResolvableArguments);
        var factory = ReflectionFactory.Of(captured.ImplementationType, reuse, made);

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
    /// <para>
    /// DryIoc 的集合包装器会把命名注册一并收进来，而 Autofac 只收无名注册。
    /// 因此为每条无名注册再登记一个内部标记键，<c>ResolveAll</c> 按这些键逐项取，
    /// 结果与 Autofac 一致。
    /// </para>
    /// <para>
    /// <b>必须复用同一个 factory 实例</b>：DryIoc 以 factory 的缓存槽位复用实例，
    /// 换一个新 factory 会让标记键与主键各自创建实例，破坏单例语义。
    /// 复用时两个键指向同一缓存，因此拿到的是同一个对象。
    /// </para>
    /// <para>
    /// 也不能改成「转发到无名键」的工厂：同一服务类型有多条无名注册时，
    /// 按无名键解析本身是歧义的（DryIoc 会抛），标记键随之全部解析失败。
    /// </para>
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
        // 根容器也是作用域：从根解析时退化为单例，与框架其余部分（以及 Autofac）一致。
        BeanLifetime.Scoped => Reuse.ScopedOrSingleton,
        _ => Reuse.Transient,
    };
}
