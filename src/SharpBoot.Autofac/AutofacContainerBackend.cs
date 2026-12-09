using Autofac;
using Autofac.Builder;
using SharpBoot.Abstractions;
using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.Autofac;

/// <summary>
/// Autofac 后端：把 <see cref="BeanRegistration"/> 映射为 Autofac 注册。
/// </summary>
/// <remarks>
/// <para>
/// 设计要点：所有实例都通过 <see cref="IBeanActivator"/> 创建，Autofac 只承担
/// 生命周期、服务键与作用域。这样构造器选择、注入与代理替换全在引擎侧，
/// 换后端（DryIoc）不需要重写激活逻辑。
/// </para>
/// <para>
/// 公开签名不出现任何 <c>Autofac.*</c> 类型：发布时容器程序集会被 ILRepack 内部化，
/// 一旦类型外泄会直接编译失败，测试里也有 API 审批守卫。
/// </para>
/// </remarks>
public sealed class AutofacContainerBackend : IContainerBackend
{
    private readonly List<BeanRegistration> _registrations = [];
    private readonly HashSet<ServiceKey> _registeredKeys = [];
    private readonly IBeanActivator _activator;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private bool _built;
    /// <summary>创建实例。</summary>
    /// <param name="activator">实例创建器，由引擎提供。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    public AutofacContainerBackend(IBeanActivator activator, ISharpBootDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(activator);
        _activator = activator;
        _diagnostics = diagnostics;
    }

    /// <inheritdoc />
    public string Name => "Autofac";

    /// <inheritdoc />
    public bool SupportsOpenGenerics => true;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">容器已构建后再登记。</exception>
    public void Register(BeanRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ObjectDisposedException.ThrowIf(_built, this);

        _registrations.Add(registration);
        foreach (var service in registration.Services)
        {
            _registeredKeys.Add(service);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// 只反映通过本后端登记过的服务键，不查询 Autofac 注册表。
    /// 这样条件装配在注册阶段就能得到稳定结果，且与容器实现无关。
    /// </remarks>
    public bool IsRegistered(ServiceKey key) => _registeredKeys.Contains(key);

    /// <inheritdoc />
    /// <remarks>
    /// 按注册条数统计：同一条注册向多个接口暴露时只计一次，便于
    /// <c>@ConditionalOnSingleCandidate</c> 判断「是否存在唯一实现」。
    /// </remarks>
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        var count = 0;
        foreach (var registration in _registrations)
        {
            foreach (var service in registration.Services)
            {
                if (service.ServiceType == serviceType && service.Name is null)
                {
                    count++;
                    break;
                }
            }
        }

        return count;
    }

    /// <inheritdoc />
    public IContainer Build()
    {
        ObjectDisposedException.ThrowIf(_built, this);

        var builder = new ContainerBuilder();
        foreach (var registration in _registrations)
        {
            if (registration.IsOpenGeneric)
            {
                RegisterOpenGeneric(builder, registration);
                continue;
            }

            RegisterConcrete(builder, registration);
        }

        _built = true;
        return new AutofacContainerView(builder.Build(), ownsScope: true, _registeredKeys);
    }

    private void RegisterConcrete(
        ContainerBuilder builder,
        BeanRegistration registration)
    {
        var captured = registration;
        var releaser = _activator as IBeanReleaser;

        // 用 RegistrationBuilder.ForDelegate 显式给出「实现类型」作为 LimitType，
        // 而不是 builder.Register(lambda)：后者的泛型参数由 lambda 返回类型推导为 object。
        var registrationBuilder = RegistrationBuilder.ForDelegate(
            registration.ImplementationType,
            (context, _) =>
            {
                // 必须重新解析 ILifetimeScope：lambda 的 IComponentContext 只在本次解析内有效，
                // 被 Lazy<T> / ObjectFactory<T> 捕获后会失效。
                var scope = context.Resolve<ILifetimeScope>();
                var activation = new AutofacActivationContext(scope, captured, _registeredKeys);
                var instance = captured.Factory is not null
                    ? captured.Factory(activation)
                    : _activator.Activate(captured, activation);

                var created = instance ?? throw new InvalidOperationException(
                    $"注册 {captured} 的创建结果为 null，容器不允许注册 null 实例。");

                // Scoped 实例挂到所属作用域的 Disposer 上：根容器与子作用域走同一条路径，
                // 释放时先跑 [PreDestroy] / DestroyMethod，再 Dispose。
                if (captured.Lifetime == BeanLifetime.Scoped)
                {
                    scope.Disposer.AddInstanceForDisposal(
                        new AutofacReleaseHandle(created, captured, releaser));
                }

                return created;
            });

        ApplyServices(registrationBuilder, registration.Services);
        ApplyLifetime(registrationBuilder, registration);

        var created = registrationBuilder.CreateRegistration();
        builder.RegisterComponent(created);

        if (registration.IsLazy)
        {
            // 延迟注册由引擎在容器构建后决定是否实例化；Autofac 侧不需要额外标记。
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Information,
                Code = DiagnosticCodes.ConditionNotMatched,
                Message = $"{registration} 标记为延迟注册，不参与 eager 实例化。",
                Source = registration.ImplementationType,
            });
        }
    }

    /// <summary>
    /// 注册开放泛型。Autofac 在解析时按闭合类型创建实例。
    /// </summary>
    /// <param name="builder">容器构建器。</param>
    /// <param name="registration">注册声明。</param>
    private void RegisterOpenGeneric(ContainerBuilder builder, BeanRegistration registration)
    {
        var registrationBuilder = builder.RegisterGeneric(registration.ImplementationType);
        foreach (var service in registration.Services)
        {
            if (service.Name is null)
            {
                registrationBuilder.As(service.ServiceType);
            }
            else
            {
                registrationBuilder.Named(service.Name, service.ServiceType);
            }
        }

        switch (registration.Lifetime)
        {
            case BeanLifetime.Singleton:
                registrationBuilder.SingleInstance();
                break;
            case BeanLifetime.Prototype:
                // 与 Spring / DryIoc 一致：容器不跟踪原型，不负责 dispose。
                registrationBuilder.InstancePerDependency().ExternallyOwned();
                break;
            case BeanLifetime.Scoped:
                registrationBuilder.InstancePerLifetimeScope();
                break;
            default:
                registrationBuilder.InstancePerDependency().ExternallyOwned();
                break;
        }
    }

    private static void ApplyServices(
        IRegistrationBuilder<object, SimpleActivatorData, SingleRegistrationStyle> builder,
        IReadOnlyList<ServiceKey> services)
    {
        foreach (var service in services)
        {
            if (service.Name is null)
            {
                builder.As(service.ServiceType);
            }
            else
            {
                builder.Named(service.Name, service.ServiceType);
            }
        }
    }

    private static void ApplyLifetime(
        IRegistrationBuilder<object, SimpleActivatorData, SingleRegistrationStyle> builder,
        BeanRegistration registration)
    {
        switch (registration.Lifetime)
        {
            case BeanLifetime.Singleton:
                builder.SingleInstance();
                break;
            case BeanLifetime.Prototype:
                // 原型不由容器释放（对齐 Spring 与 DryIoc）：Autofac 的默认行为会把
                // 瞬时实例挂到当前作用域上 dispose，这里显式关掉。
                builder.InstancePerDependency().ExternallyOwned();
                break;
            case BeanLifetime.Scoped:
                // 释放由 AutofacReleaseHandle 通过作用域 Disposer 负责，
                // 声明外部所有可避免 Autofac 再 dispose 一次。
                builder.InstancePerLifetimeScope().ExternallyOwned();
                break;
            default:
                builder.InstancePerDependency().ExternallyOwned();
                break;
        }
    }
}
