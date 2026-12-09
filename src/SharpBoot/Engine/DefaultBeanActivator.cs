using System.Reflection;
using System.Runtime.CompilerServices;
using SharpBoot.Abstractions;
using SharpBoot.Metadata;

namespace SharpBoot.Engine;

/// <summary>
/// 默认激活器：按 <see cref="ComponentDescriptor"/> 完成构造、成员注入与注入方法调用。
/// </summary>
/// <remarks>
/// <para>
/// 循环依赖策略（docs/decisions.md §5.3）：<b>不支持循环依赖</b>，包括属性/字段注入形成的环。
/// 检测到环时抛出 <see cref="CircularDependencyException"/> 并给出完整链路。
/// 需要打破环时用 <c>[Lazy]</c> 或 <c>ObjectFactory&lt;T&gt;</c>，或改为由调用方按需获取。
/// </para>
/// <para>
/// 生命周期回调（<c>[PostConstruct]</c>/<c>InitMethod</c>）与代理替换由生命周期任务负责，
/// 本类只保证「构造 + 注入」完成。
/// </para>
/// </remarks>
public sealed class DefaultBeanActivator : IBeanActivator, IBeanReleaser
{
    private static readonly AsyncLocal<ActivationState?> State = new();

    private readonly IPropertyResolver _propertyResolver;
    private readonly IConfigurationView? _configuration;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private LifecycleInvoker _lifecycle = LifecycleInvoker.Empty;
    private readonly List<(object Instance, ComponentDescriptor Descriptor)> _managed = [];
    private readonly object _managedLock = new();

    /// <summary>
    /// 切面织入器。引擎在创建后端前设置；未设置时行为与不支持 AOP 完全一致。
    /// </summary>
    internal Aop.AspectWeaver? Aspects { get; set; }

    /// <summary>
    /// 装配期日志目标。引擎在创建后端前设置，用于记录每次激活。
    /// </summary>
    /// <remarks>
    /// 用属性而不是构造参数，是为了不破坏已有的构造重载；
    /// 未设置时不输出任何日志。
    /// </remarks>
    internal ISharpBootLogger Logger { get; set; } = NullSharpBootLogger.Instance;

    /// <summary>
    /// 设置生命周期执行器。引擎在容器构建后注入，因为后置处理器本身要从容器解析。
    /// </summary>
    /// <param name="invoker">执行器。</param>
    internal void UseLifecycle(LifecycleInvoker invoker)
    {
        ArgumentNullException.ThrowIfNull(invoker);
        _lifecycle = invoker;
    }

    /// <summary>
    /// 执行一个 Scoped 实例的销毁回调。由容器后端在作用域释放时调用。
    /// </summary>
    /// <param name="instance">被释放的实例。</param>
    /// <param name="registration">对应的注册声明。</param>
    /// <remarks>
    /// <para>
    /// 单例不走这里：它们的销毁由 <see cref="Shutdown"/> 统一按逆序执行，
    /// 以保证「后创建的先销毁」这一与依赖关系一致的顺序。
    /// </para>
    /// <para>
    /// 原型同样不走这里——与 Spring 一致，容器不跟踪 prototype 的销毁
    /// （实例的 <see cref="IDisposable.Dispose"/> 仍由宿主自行负责）。
    /// </para>
    /// </remarks>
    void IBeanReleaser.Release(object instance, BeanRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(registration);

        // 模块手工登记的注册没有元数据，也就没有声明的销毁回调。
        if (registration.Descriptor is not { } descriptor)
        {
            return;
        }

        try
        {
            _lifecycle.Destroy(instance, descriptor);
        }
        catch (Exception ex)
        {
            // 容器的释放流程不能因为一个 Bean 出错而中断。
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.LifecycleCallbackFailed,
                Message = $"{descriptor.DisplayName} 销毁失败：{ex.Message}",
                Source = descriptor.ImplementationType,
            });
        }
    }

    /// <summary>
    /// 逆序执行所有已创建实例的销毁回调（<c>[PreDestroy]</c> → <c>DestroyMethod</c>）。
    /// </summary>
    /// <remarks>
    /// 由应用层在释放容器前调用。逆序是刻意的：后创建的实例可能依赖先创建的，
    /// 释放顺序应与创建顺序相反。
    /// </remarks>
    internal void Shutdown()
    {
        List<(object Instance, ComponentDescriptor Descriptor)> snapshot;
        lock (_managedLock)
        {
            snapshot = [.. _managed];
            _managed.Clear();
        }

        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            try
            {
                _lifecycle.Destroy(snapshot[i].Instance, snapshot[i].Descriptor);
            }
            catch (Exception ex)
            {
                _diagnostics?.Write(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.LifecycleCallbackFailed,
                    Message = $"{snapshot[i].Descriptor.DisplayName} 销毁失败：{ex.Message}",
                    Source = snapshot[i].Descriptor.ImplementationType,
                });
            }
        }
    }

    /// <summary>创建实例。</summary>
    /// <param name="propertyResolver">配置值解析器。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    /// <remarks>
    /// 配置视图从 <see cref="Configuration.PlaceholderPropertyResolver.Configuration"/> 自动取得；
    /// 使用自定义 <see cref="IPropertyResolver"/> 且需要 <c>[ConfigurationProperties]</c> 绑定时，
    /// 请用带 <see cref="IConfigurationView"/> 的重载。
    /// </remarks>
    public DefaultBeanActivator(IPropertyResolver propertyResolver, ISharpBootDiagnostics? diagnostics = null)
        : this(
            propertyResolver,
            (propertyResolver as Configuration.PlaceholderPropertyResolver)?.Configuration,
            diagnostics)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="propertyResolver">配置值解析器。</param>
    /// <param name="configuration">配置视图，供 <c>[ConfigurationProperties]</c> 绑定使用。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    public DefaultBeanActivator(
        IPropertyResolver propertyResolver,
        IConfigurationView? configuration,
        ISharpBootDiagnostics? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(propertyResolver);
        _propertyResolver = propertyResolver;
        _configuration = configuration;
        _diagnostics = diagnostics;
    }

    /// <inheritdoc />
    /// <exception cref="ActivationException">注册缺少组件元数据。</exception>
    /// <exception cref="CircularDependencyException">存在构造器循环依赖。</exception>
    /// <exception cref="InjectionException">注入失败且成员为必填。</exception>
    public object Activate(BeanRegistration registration, IActivationContext context)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(context);

        var descriptor = registration.Descriptor;
        if (descriptor is null)
        {
            // 模块手工登记的注册没有扫描元数据：退化为「按构造器创建 + 构造参数按类型解析」，
            // 不做属性/字段注入与生命周期回调。这比直接报错更符合直觉，
            // 也让 IocModule / 注册器能登记不参与注解体系的第三方类型。
            return CreateWithoutDescriptor(registration, context);
        }

        var state = State.Value ??= new ActivationState();
        var type = descriptor.ImplementationType;

        if (state.Frames.Contains(type))
        {
            var chain = state.Frames
                .SkipWhile(frame => frame != type)
                .Select(static frame => frame.Name)
                .Append(type.Name);
            throw new CircularDependencyException(chain);
        }

        state.Frames.Add(type);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (Logger.IsEnabled(SharpBootLogLevel.Debug))
            {
                var depth = state.Frames.Count - 1;
                Logger.Log(
                    SharpBootLogLevel.Debug,
                    $"{new string(' ', depth * 2)}创建 {descriptor.DisplayName}（{descriptor.Lifetime}）");
            }

            var instance = CreateInstance(descriptor, context);
            InjectMembers(descriptor, instance, context);
            InvokeInjectionMethods(descriptor, instance, context);

            // 生命周期回调在注入之后、返回给容器之前执行。
            // 后置处理器可能替换实例，因此必须使用它的返回值。
            var initialized = _lifecycle.Initialize(instance, descriptor, context.RequestedService);

            // 只为单例登记销毁回调：Scoped 的存活期由作用域决定，交给后端在作用域释放时
            // 通过 IBeanReleaser 回调；原型与 Spring 一致不跟踪销毁。
            if (registration.Lifetime == BeanLifetime.Singleton)
            {
                lock (_managedLock)
                {
                    _managed.Add((initialized, descriptor));
                }
            }

            if (Logger.IsEnabled(SharpBootLogLevel.Trace))
            {
                Logger.Log(
                    SharpBootLogLevel.Trace,
                    $"完成 {descriptor.DisplayName}，耗时 {timer.Elapsed.TotalMilliseconds:F2} ms");
            }

            return initialized;
        }
        finally
        {
            state.Frames.RemoveAt(state.Frames.Count - 1);
            if (state.Frames.Count == 0)
            {
                State.Value = null;
            }
        }
    }

    /// <summary>
    /// 为缺少元数据的注册创建实例：按构造器解析参数，不做成员注入。
    /// </summary>
    /// <param name="registration">注册声明。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>实例。</returns>
    /// <remarks>
    /// <para>
    /// 这类注册来自宿主 / <c>IServiceCollection</c>（见 docs/decisions.md §1.3），
    /// 没有扫描期元数据，因此拿不到 <c>[Autowired(Required = false)]</c> 这类声明。
    /// 语义与 <c>ActivatorUtilities</c> 对齐：
    /// </para>
    /// <list type="bullet">
    /// <item>能从容器解析的参数 → 注入；</item>
    /// <item>解析不到但参数有默认值 → 用默认值；</item>
    /// <item>解析不到、无默认值、且是<b>框架服务</b>（见下）→ 用该类型的默认值（引用类型为 <see langword="null"/>）。</item>
    /// </list>
    /// <para>
    /// 之所以对「框架服务」放宽：真实宿主会注册大量可空依赖的提供者
    /// （例如 <c>EventLogLoggerProvider(EventLogSettings settings)</c>，未启用时 settings 不注册）。
    /// 若一律按必填处理，宿主启动就会失败——这是标准 DI 容器都不会做的。
    /// 用户自己的类型仍然按必填处理，以免掩盖真正的配置缺失。
    /// </para>
    /// </remarks>
    private object CreateWithoutDescriptor(BeanRegistration registration, IActivationContext context)
    {
        var type = registration.ImplementationType;

        // 与 ActivatorUtilities 一致：挑「能解析参数最多」的公开构造器，而不是参数最多的。
        // 框架服务常有多个重载（例如 LoggerFactory 有 1 参和 4 参两个），
        // 参数最多的那个往往依赖未注册的可选服务，硬选它会失败。
        var constructor = SelectDependencyConstructor(type, context);
        var parameters = constructor.GetParameters();
        var arguments = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var required = !IsFrameworkService(parameter.ParameterType);

            arguments[i] = ResolveByType(
                parameter.ParameterType,
                parameter,
                qualifier: null,
                descriptor: null,
                context,
                required,
                displayName: $"{type.Name}.{parameter.Name}");
        }

        try
        {
            return constructor.Invoke(arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ActivationException(
                $"创建 {type.FullName} 时构造器抛出异常：{ex.InnerException.Message}", ex.InnerException);
        }
    }

    /// <summary>
    /// 选择「能解析参数最多」的公开构造器，用于无元数据的注册。
    /// </summary>
    /// <param name="type">实现类型。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>选中的构造器。</returns>
    /// <exception cref="ActivationException">没有公开构造器。</exception>
    /// <remarks>
    /// 规则与 <c>ActivatorUtilities</c> 对齐：按「参数可解析或可空」的数量降序，
    /// 相同则取参数较少者（更保守）。不消耗实例：判断只用
    /// <see cref="IContainer.IsRegistered"/> 与 <see cref="IContainer.CountRegistrations"/>。
    /// </remarks>
    private static ConstructorInfo SelectDependencyConstructor(Type type, IActivationContext context)
    {
        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new ActivationException(
                $"类型 {type.FullName} 没有公开构造器；请改用 @Bean 工厂方法注册。");
        }

        if (constructors.Length == 1)
        {
            return constructors[0];
        }

        return constructors
            .OrderByDescending(constructor => constructor.GetParameters().Count(
                parameter => CanResolve(parameter, context)))
            .ThenBy(constructor => constructor.GetParameters().Length)
            .First();
    }

    /// <summary>判断某参数能否被满足：可解析、有默认值，或允许为 null。</summary>
    /// <param name="parameter">参数。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>能满足返回 <see langword="true"/>。</returns>
    private static bool CanResolve(ParameterInfo parameter, IActivationContext context)
    {
        if (parameter.HasDefaultValue)
        {
            return true;
        }

        var parameterType = parameter.ParameterType;
        if (!parameterType.IsValueType || Nullable.GetUnderlyingType(parameterType) is not null)
        {
            // 引用类型与可空值类型允许注入默认值（null / 空集合）。
            return true;
        }

        return context.Container.IsRegistered(ServiceKey.Of(parameterType));
    }

    /// <summary>
    /// 判断是否为「框架服务」类型：解析不到时可以安全地传 <see langword="null"/>。
    /// </summary>
    /// <param name="type">参数类型。</param>
    /// <returns>属于框架命名空间返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 只认 <c>Microsoft.Extensions.*</c> / <c>System.*</c> 两类命名空间里的类型。
    /// 应用自己的类型不在其中，因此「宿主注册的组件缺依赖」仍会明确报错。
    /// </remarks>
    private static bool IsFrameworkService(Type type)
    {
        var ns = type.Namespace;
        return ns is not null
            && (ns.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
                || ns.StartsWith("System.", StringComparison.Ordinal));
    }

    private object CreateInstance(ComponentDescriptor descriptor, IActivationContext context)
    {
        // 配置绑定类不走构造器 / 工厂路径：实例的每个成员都来自配置。
        if (descriptor.ConfigurationPrefix is not null)
        {
            return BindConfiguration(descriptor);
        }

        if (descriptor.FactoryMethod is not null)
        {
            return InvokeFactoryMethod(descriptor, context);
        }

        var constructor = descriptor.Constructor ?? SelectConstructor(descriptor.ImplementationType);
        var parameters = constructor.GetParameters();
        var arguments = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];

            // 按「参数位置」匹配注入点，不用 ReferenceEquals(p.Parameter, parameter)：
            // ConstructorInfo.GetParameters() 不保证返回同一个 ParameterInfo 实例
            // （首次并发调用时各线程可能各自创建），引用相等会偶发失效，
            // 症状是 [Qualifier]/[Value] 被静默丢弃、按类型解析报「多候选」。
            var point = descriptor.InjectionPoints.FirstOrDefault(
                p => p.Kind == InjectionKind.ConstructorParameter
                    && p.Parameter is not null
                    && p.Parameter.Position == parameter.Position);

            arguments[i] = point is null
                ? ResolveByType(parameter.ParameterType, parameter, null, descriptor, context)
                : ResolveValue(point, context);
        }

        try
        {
            return constructor.Invoke(arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ActivationException(
                $"创建 {descriptor.ImplementationType.FullName} 时构造器抛出异常：{ex.InnerException.Message}",
                ex.InnerException);
        }
    }

    /// <summary>
    /// 按 <c>[ConfigurationProperties]</c> 声明把配置绑定成实例。
    /// </summary>
    /// <param name="descriptor">组件描述。</param>
    /// <returns>绑定得到的实例。</returns>
    /// <exception cref="InjectionException">绑定失败且声明了 ValidateOnStart。</exception>
    private object BindConfiguration(ComponentDescriptor descriptor)
    {
        var prefix = descriptor.ConfigurationPrefix!;
        var type = descriptor.ImplementationType;

        if (_configuration is null)
        {
            throw new ActivationException(
                $"{type.Name} 标注了 [ConfigurationProperties(\"{prefix}\")]，但激活器没有配置视图；"
                + "请在构造 DefaultBeanActivator 时传入 IConfigurationView。");
        }

        var result = Configuration.ConfigurationBinder.Bind(
            _configuration,
            prefix,
            type,
            descriptor.ConfigurationIgnoreUnknownFields);

        if (result.Value is not null)
        {
            return result.Value;
        }

        var message = result.Error ?? $"{type.Name} 配置绑定失败。";
        _diagnostics?.Write(new SharpBootDiagnostic
        {
            Level = descriptor.ConfigurationValidateOnStart
                ? SharpBootDiagnosticLevel.Error
                : SharpBootDiagnosticLevel.Warning,
            Code = DiagnosticCodes.ConfigurationBindingFailed,
            Message = message,
            Source = type,
        });

        if (descriptor.ConfigurationValidateOnStart)
        {
            throw new InjectionException(message);
        }

        // 不校验时仍然创建空实例：成员保留默认值，应用继续启动。
        return Activator.CreateInstance(type)
            ?? throw new InjectionException($"{message}（且无法创建空实例）");
    }

    private object InvokeFactoryMethod(ComponentDescriptor descriptor, IActivationContext context)
    {
        var method = descriptor.FactoryMethod!;
        var declaringType = descriptor.FactoryDeclaringType
            ?? throw new ActivationException($"@Bean 方法 {method.Name} 缺少所属配置类型。");

        var owner = context.ResolveOptional(ServiceKey.Of(declaringType))
            ?? throw new ActivationException(
                $"@Bean 方法 {method.Name} 所属的配置类型 {declaringType.FullName} 未注册，"
                + "请确保该配置类本身也被扫描到。");

        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            arguments[i] = ResolveByType(parameters[i].ParameterType, parameters[i], null, descriptor, context);
        }

        try
        {
            var result = method.Invoke(owner, arguments);
            return UnwrapAwaitable(result, method.Name);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ActivationException(
                $"调用 @Bean 方法 {declaringType.Name}.{method.Name} 时抛出异常：{ex.InnerException.Message}",
                ex.InnerException);
        }
    }

    private object UnwrapAwaitable(object? result, string methodName)
    {
        if (result is null)
        {
            throw new ActivationException($"@Bean 方法 {methodName} 返回 null，容器不允许注册 null 实例。");
        }

        var type = result.GetType();
        if (!type.IsGenericType)
        {
            if (result is Task task)
            {
                task.GetAwaiter().GetResult();
                throw new ActivationException(
                    $"@Bean 方法 {methodName} 返回非泛型 Task，无法作为 Bean；请改为同步返回或 Task<T>。");
            }

            return result;
        }

        var definition = type.GetGenericTypeDefinition();
        if (definition != typeof(Task<>) && definition != typeof(ValueTask<>))
        {
            return result;
        }

        // 同步等待：激活本身是同步路径，异步工厂的等待在这里收敛。
        object? value;
        if (definition == typeof(Task<>))
        {
            value = type.GetProperty("Result")!.GetValue(result);
        }
        else
        {
            var asTask = type.GetMethod("AsTask")!.Invoke(result, null)!;
            value = asTask.GetType().GetProperty("Result")!.GetValue(asTask);
        }

        return value ?? throw new ActivationException($"@Bean 方法 {methodName} 的异步结果为空。");
    }

    private void InjectMembers(ComponentDescriptor descriptor, object instance, IActivationContext context)
    {
        foreach (var point in descriptor.InjectionPoints)
        {
            switch (point.Kind)
            {
                case InjectionKind.Property:
                case InjectionKind.Field:
                    SetMemberValue(point, instance, ResolveValue(point, context));
                    break;
                default:
                    break;
            }
        }
    }

    private void InvokeInjectionMethods(ComponentDescriptor descriptor, object instance, IActivationContext context)
    {
        foreach (var autowired in descriptor.AutowiredMethods)
        {
            var parameters = autowired.Method.GetParameters();
            var arguments = new object?[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                arguments[i] = i < autowired.Parameters.Count
                    ? ResolveValue(autowired.Parameters[i], context)
                    : ResolveByType(parameters[i].ParameterType, parameters[i], null, descriptor, context);
            }

            try
            {
                var result = autowired.Method.Invoke(instance, arguments);
                if (result is Task task)
                {
                    task.GetAwaiter().GetResult();
                }
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw new InjectionException(
                    $"[Autowired] 方法 {descriptor.ImplementationType.Name}.{autowired.Method.Name} 抛出异常："
                    + ex.InnerException.Message,
                    ex.InnerException);
            }
        }
    }

    private static void SetMemberValue(InjectionPoint point, object instance, object? value)
    {
        switch (point.Member)
        {
            case PropertyInfo property:
                property.SetValue(instance, value);
                break;
            case FieldInfo field:
                field.SetValue(instance, value);
                break;
            default:
                throw new InjectionException($"不支持的注入成员类型：{point.Member.MemberType}。");
        }
    }

    private object? ResolveValue(InjectionPoint point, IActivationContext context)
    {
        if (point.ValueText is not null)
        {
            return ResolveConfigurationValue(point);
        }

        return ResolveByType(
            point.TargetType,
            point.Parameter,
            point.Qualifier,
            descriptor: null,
            context,
            point.Required,
            point.DisplayName);
    }

    private object? ResolveConfigurationValue(InjectionPoint point)
    {
        try
        {
            // 解析器支持完整语义时（环境变量模式、缺省值、忽略失败）按 [Value] 的声明转交，
            // 否则退化为最基础的占位符替换。
            if (_propertyResolver is IConfigurationValueResolver rich)
            {
                var resolved = rich.Resolve(
                    point.ValueText!,
                    point.TargetType,
                    point.DisplayName,
                    point.EnvironmentVariableMode,
                    point.ValueDefault,
                    point.IgnoreUnresolvablePlaceholders);

                return resolved ?? DefaultFor(point.TargetType);
            }

            var value = _propertyResolver.Resolve(point.ValueText!, point.TargetType, point.DisplayName);
            return value ?? point.ValueDefault ?? DefaultFor(point.TargetType);
        }
        catch (Exception ex) when (ex is InjectionException or NotSupportedException)
        {
            if (point.Required)
            {
                throw;
            }

            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.ConditionNotMatched,
                Message = $"{point.DisplayName} 的配置 '{point.ValueText}' 解析失败，已使用缺省值：{ex.Message}",
                Source = point.TargetType,
            });

            return point.ValueDefault ?? DefaultFor(point.TargetType);
        }
    }

    /// <summary>
    /// 解析注入值，并在需要时织入切面代理。
    /// </summary>
    /// <remarks>
    /// 织入放在这里而不是激活器末尾，是因为一条注册可能同时暴露多个服务：
    /// 激活只发生一次，而代理必须按「调用方声明的服务类型」生成。
    /// 延迟包装（<c>Lazy&lt;T&gt;</c>/<c>ObjectFactory&lt;T&gt;</c>）与集合包装本身不织入，
    /// 集合的元素在 <see cref="CreateSequence"/> 里逐个织入。
    /// </remarks>
    private object? ResolveByType(
        Type targetType,
        ParameterInfo? parameter,
        string? qualifier,
        ComponentDescriptor? descriptor,
        IActivationContext context,
        bool required = true,
        string? displayName = null)
    {
        // 容器自身：返回当前视图，不经过容器解析。
        // 它们必须先于容器存在，注册进后端只会造成循环。
        // 见 SelfResolvingContainerView 的说明。
        if (qualifier is null)
        {
            if (targetType == typeof(IContainer))
            {
                return context.Container;
            }

            if (targetType == typeof(IServiceScope))
            {
                return CurrentScopeWrapper.For(context.Container);
            }
        }

        var value = ResolveByTypeCore(targetType, parameter, qualifier, descriptor, context, required, displayName);

        if (value is null || Aspects is not { IsEnabled: true } weaver || IsWrapped(targetType))
        {
            return value;
        }

        return weaver.Weave(targetType, value, descriptor?.DisplayName);
    }

    /// <summary>判断类型是否由注入点自行包装（延迟、工厂或集合），这类结果不直接织入。</summary>
    private static bool IsWrapped(Type type)
    {
        if (type.IsArray)
        {
            return true;
        }

        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(Lazy<>)
            || definition == typeof(ObjectFactory<>)
            || definition == typeof(IEnumerable<>)
            || definition == typeof(Dictionary<,>)
            || definition == typeof(IDictionary<,>)
            || definition == typeof(IReadOnlyDictionary<,>);
    }

    private object? ResolveByTypeCore(
        Type targetType,
        ParameterInfo? parameter,
        string? qualifier,
        ComponentDescriptor? descriptor,
        IActivationContext context,
        bool required = true,
        string? displayName = null)
    {
        var name = displayName ?? $"{descriptor?.DisplayName ?? "参数"}.{parameter?.Name ?? targetType.Name}";

        // Lazy<T>：延迟到首次访问再解析，可用来打破构造器环的替代方案。
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Lazy<>))
        {
            var inner = targetType.GetGenericArguments()[0];
            return CreateLazy(inner, qualifier, context, name);
        }

        // ObjectFactory<T>：语义同 Lazy，但每次访问都重新解析，且允许失败。
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(ObjectFactory<>))
        {
            var inner = targetType.GetGenericArguments()[0];
            return CreateObjectFactory(inner, qualifier, context, name);
        }

        // IEnumerable<T>：拿到该服务的全部无名注册。
        // 暂不支持 List<T> / IList<T> 等其它集合形态（见 docs/decisions.md §5.5）。
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            var inner = targetType.GetGenericArguments()[0];
            return CreateSequence(inner, context);
        }

        // 「Bean 名称 → 实例」映射，对应 Spring 的 Map<String, T>。
        // 与集合注入互补：集合只收无名键，映射只收具名键。
        if (TryGetDictionaryValueType(targetType, out var keyType) && keyType == typeof(string))
        {
            var valueType = targetType.GetGenericArguments()[1];
            return CreateNamedMap(valueType, context);
        }

        // 无名称限定时先检查候选数量：多个候选属于歧义，需按 [Primary] 或报错处理，
        // 不能像 Autofac 那样静默返回最后一个注册。
        object? instance;
        try
        {
            instance = ResolveSingle(targetType, qualifier, parameter, context, required, name);
        }
        catch (Exception ex) when (!required && ex is not InjectionException)
        {
            // 可选注入点：底层容器抛出的任何解析失败都视为「取不到」，不向上冒泡。
            // 典型场景是宿主注册的框架服务（例如 DryIoc 对多构造器类型抛
            // UnableToSelectSinglePublicConstructorFromMultiple），它们缺依赖时应注入默认值。
            return DefaultFor(targetType);
        }

        if (instance is not null)
        {
            return instance;
        }

        if (parameter?.HasDefaultValue == true)
        {
            return parameter.DefaultValue;
        }

        if (!required)
        {
            return DefaultFor(targetType);
        }

        var qualifierHint = qualifier is null ? string.Empty : $"（名称限定：{qualifier}）";
        throw new InjectionException(
            $"{name} 无法注入：容器中没有 {KeyText(targetType)}{qualifierHint} 的注册，"
            + "且该注入点要求必填。请检查扫描范围或改为 [Autowired(Required = false)]。");
    }

    /// <summary>
    /// 按类型（可选名称）解析单个实例，处理多候选歧义。
    /// </summary>
    /// <param name="targetType">目标类型。</param>
    /// <param name="qualifier">名称限定。</param>
    /// <param name="parameter">注入参数（用于取构造参数默认值）。</param>
    /// <param name="context">激活上下文。</param>
    /// <param name="required">是否必填。</param>
    /// <param name="name">诊断名。</param>
    /// <returns>实例；解析不到时返回 <see langword="null"/>。</returns>
    /// <exception cref="InjectionException">多候选且无 <c>[Primary]</c>。</exception>
    private static object? ResolveSingle(
        Type targetType,
        string? qualifier,
        ParameterInfo? parameter,
        IActivationContext context,
        bool required,
        string name)
    {
        if (qualifier is not null)
        {
            return context.ResolveOptional(ServiceKey.Of(targetType, qualifier));
        }

        var candidates = context.Container.CountRegistrations(targetType);
        if (candidates <= 1)
        {
            return candidates == 0 ? null : context.ResolveOptional(ServiceKey.Of(targetType));
        }

        var primary = context.ResolveOptional(ServiceKey.Of(targetType, ServiceKey.PrimaryName));
        if (primary is not null)
        {
            return primary;
        }

        if (parameter?.HasDefaultValue == true)
        {
            return parameter.DefaultValue;
        }

        if (!required)
        {
            return DefaultFor(targetType);
        }

        var names = context.Container.ResolveAll(targetType)
            .Select(static candidate => candidate.GetType().Name)
            .Distinct();

        throw new InjectionException(
            $"{name} 无法注入：{KeyText(targetType)} 有 {candidates} 个候选"
            + $"（{string.Join(", ", names)}），且没有 [Primary]。"
            + "请用 [Qualifier] 指定名称，或给其中之一标注 [Primary]。");
    }

    private static string KeyText(Type type) => type.FullName ?? type.Name;

    private static object CreateLazy(Type inner, string? qualifier, IActivationContext context, string name)
    {
        var factory = typeof(DefaultBeanActivator)
            .GetMethod(nameof(CreateLazyCore), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(inner);

        return factory.Invoke(null, [context, qualifier, name])
            ?? throw new InjectionException($"{name} 的 Lazy<{inner.Name}> 创建失败。");
    }

    private static Lazy<T> CreateLazyCore<T>(IActivationContext context, string? qualifier, string name)
        => new(() => ResolveRequired<T>(context, qualifier, name), LazyThreadSafetyMode.ExecutionAndPublication);

    private static object CreateObjectFactory(Type inner, string? qualifier, IActivationContext context, string name)
    {
        var factory = typeof(DefaultBeanActivator)
            .GetMethod(nameof(CreateObjectFactoryCore), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(inner);

        return factory.Invoke(null, [context, qualifier])
            ?? throw new InjectionException($"{name} 的 ObjectFactory<{inner.Name}> 创建失败。");
    }

    private static object CreateObjectFactoryCore<T>(IActivationContext context, string? qualifier)
        => new ActivationObjectFactory<T>(context, qualifier);

    /// <summary>
    /// 构造 <c>IEnumerable&lt;T&gt;</c> 注入所需的数组。
    /// </summary>
    /// <param name="inner">元素类型。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>元素数组。</returns>
    /// <remarks>
    /// 返回数组而不是 <c>List&lt;T&gt;</c>：数组同时满足
    /// <c>IEnumerable&lt;T&gt;</c>，是与后端能力无关的最小形态。
    /// </remarks>
    private object CreateSequence(Type inner, IActivationContext context)
    {
        var all = context.Container.ResolveAll(inner);

        // 逐项防御：宿主会注册大量框架服务，其中某些在特定环境下无法构造
        // （例如 JsonConsoleFormatter 需要非空的 writer options）。
        // 集合语义是「能用的都给你」，一项失败不该让整个注入失败——
        // 这与 MS.DI 逐项解析集合的行为一致。
        var values = new List<object>(all.Count);
        foreach (var item in all)
        {
            if (item is null)
            {
                continue;
            }

            // 注入路径不经过 AopContainerView（后端给的是自己的视图），因此在这里补织入。
            // 织入器按目标实例记忆化，与容器层重复调用也只会得到一个代理。
            values.Add(Aspects is { IsEnabled: true } weaver ? weaver.Weave(inner, item) : item);
        }

        var array = Array.CreateInstance(inner, values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            array.SetValue(values[i], i);
        }

        return array;
    }

    /// <summary>
    /// 构造「Bean 名称 → 实例」字典，对应 Spring 的 <c>Map&lt;String, T&gt;</c>。
    /// </summary>
    /// <param name="valueType">值类型（即被映射的服务类型）。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>字典实例。</returns>
    /// <remarks>
    /// 只收具名注册：无名键（按类型解析用）与 <c>[Primary]</c> 专用键都不进入结果，
    /// 否则同一个实现会在字典里出现两次、键还是推导出来的类名。
    /// </remarks>
    private object CreateNamedMap(Type valueType, IActivationContext context)
    {
        var named = context.Container.ResolveAllNamed(valueType);
        var dictionary = (System.Collections.IDictionary)Activator
            .CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), valueType))!;

        foreach (var pair in named)
        {
            dictionary[pair.Key] = Aspects is { IsEnabled: true } weaver
                ? weaver.Weave(valueType, pair.Value)
                : pair.Value;
        }

        return dictionary;
    }

    /// <summary>判断是否为「键值映射」形态，并取出键类型。</summary>
    /// <param name="type">目标类型。</param>
    /// <param name="keyType">键类型。</param>
    /// <returns>是受支持的映射返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 覆盖 <c>Dictionary&lt;K,V&gt;</c>、<c>IDictionary&lt;K,V&gt;</c> 与 <c>IReadOnlyDictionary&lt;K,V&gt;</c>。
    /// 构造结果统一是 <see cref="Dictionary{TKey,TValue}"/>，三种声明都能直接赋值。
    /// </remarks>
    private static bool TryGetDictionaryValueType(Type type, out Type keyType)
    {
        if (type.IsGenericType && type.GetGenericArguments().Length == 2)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>)
                || definition == typeof(IDictionary<,>)
                || definition == typeof(IReadOnlyDictionary<,>))
            {
                keyType = type.GetGenericArguments()[0];
                return true;
            }
        }

        keyType = null!;
        return false;
    }

    private static T ResolveRequired<T>(IActivationContext context, string? qualifier, string name)
    {
        if (qualifier is not null)
        {
            var named = context.ResolveOptional(ServiceKey.Of(typeof(T), qualifier));
            if (named is not null)
            {
                return (T)named;
            }
        }

        var instance = context.ResolveOptional(ServiceKey.Of<T>());
        return instance is null
            ? throw new InjectionException($"{name} 延迟解析 {typeof(T).FullName} 失败：没有对应注册。")
            : (T)instance;
    }

    /// <summary>
    /// 取类型的「默认值」，用于可选注入点解析失败的兜底。
    /// </summary>
    /// <param name="type">目标类型。</param>
    /// <returns>可注入的默认值。</returns>
    /// <remarks>
    /// 集合要返回<b>空集合</b>而不是 <see langword="null"/>：框架服务普遍按
    /// 「<c>IEnumerable&lt;T&gt;</c> 至少有零个元素」编写（例如日志的
    /// <c>JsonConsoleFormatter(IEnumerable&lt;JsonWriterOptions&gt;)</c>），
    /// 注入 <see langword="null"/> 会在框架内部触发 <see cref="NullReferenceException"/>。
    /// 这也与 MS.DI「空集合而非 null」的语义一致。
    /// </remarks>
    private static object? DefaultFor(Type type)
    {
        if (type.IsValueType && Nullable.GetUnderlyingType(type) is null)
        {
            return RuntimeHelpers.GetUninitializedObject(type);
        }

        if (type.IsArray)
        {
            return Array.CreateInstance(type.GetElementType()!, 0);
        }

        if (type.IsGenericType
            && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        }

        return null;
    }

    private static ConstructorInfo SelectConstructor(Type type)
    {
        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new ActivationException(
                $"类型 {type.FullName} 没有公开构造器；请改用 @Bean 工厂方法注册。");
        }

        var marked = constructors
            .Where(static c => c.GetCustomAttribute<Attributes.AutowiredAttribute>(false) is not null)
            .ToArray();
        if (marked.Length > 1)
        {
            throw new ActivationException(
                $"类型 {type.FullName} 有 {marked.Length} 个 [Autowired] 构造器，只能有一个。");
        }

        return marked.Length == 1
            ? marked[0]
            : constructors.OrderByDescending(static c => c.GetParameters().Length).First();
    }

    private sealed class ActivationState
    {
        public List<Type> Frames { get; } = [];
    }

    /// <summary><see cref="ObjectFactory{T}"/> 的实现。</summary>
    private sealed class ActivationObjectFactory<T> : ObjectFactory<T>
    {
        private readonly IActivationContext _context;
        private readonly string? _qualifier;

        internal ActivationObjectFactory(IActivationContext context, string? qualifier)
        {
            _context = context;
            _qualifier = qualifier;
        }

        /// <inheritdoc />
        public override T GetObject()
            => ResolveRequired<T>(_context, _qualifier, $"ObjectFactory<{typeof(T).Name}>");

        /// <inheritdoc />
        public override bool TryGetObject(out T? value)
        {
            var instance = _qualifier is null
                ? _context.ResolveOptional(ServiceKey.Of<T>())
                : _context.ResolveOptional(ServiceKey.Of(typeof(T), _qualifier))
                    ?? _context.ResolveOptional(ServiceKey.Of<T>());

            value = instance is null ? default : (T)instance;
            return instance is not null;
        }
    }
}
