using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;

namespace SharpBoot.Scanning;

/// <summary>
/// 从类型构建 <see cref="ComponentDescriptor"/>：服务推导、构造器选择、注入点与切面描述。
/// </summary>
internal sealed class DescriptorBuilder
{
    private readonly ScanOptions _options;
    private readonly List<SharpBootDiagnostic> _diagnostics;

    internal DescriptorBuilder(ScanOptions options, List<SharpBootDiagnostic> diagnostics)
    {
        _options = options;
        _diagnostics = diagnostics;
    }

    /// <summary>构建类级注册描述。</summary>
    /// <param name="type">实现类型。</param>
    /// <param name="component">组件注解。</param>
    /// <param name="source">发现来源。</param>
    /// <param name="bindable">配置绑定声明；非绑定类为 <see langword="null"/>。</param>
    /// <returns>组件描述。</returns>
    internal ComponentDescriptor BuildClass(
        Type type,
        ComponentAttribute component,
        RegistrationSource source,
        ConfigurationPropertiesAttribute? bindable = null)
    {
        var constructor = SelectConstructor(type);
        var injectionPoints = new List<InjectionPoint>();
        if (constructor is not null)
        {
            foreach (var parameter in constructor.GetParameters())
            {
                injectionPoints.Add(CreateParameterInjectionPoint(type, constructor, parameter));
            }
        }

        CollectMemberInjectionPoints(type, injectionPoints);
        var autowiredMethods = CollectAutowiredMethods(type);

        return new ComponentDescriptor
        {
            ImplementationType = type,
            Source = source,
            Component = component,
            Services = BuildServices(type, component),
            Lifetime = ResolveLifetime(type, component),
            IsPrimary = type.GetCustomAttribute<PrimaryAttribute>(true) is not null,
            IsLazy = type.GetCustomAttribute<LazyAttribute>(true) is not null,
            IsOpenGeneric = type.IsGenericTypeDefinition,
            Order = type.GetCustomAttribute<OrderAttribute>(true)?.Order ?? 0,
            InitMethod = component.InitMethod,
            DestroyMethod = component.DestroyMethod,
            DependsOn = BuildDependsOn(type),
            InjectionPoints = injectionPoints,
            Constructor = constructor,
            AutowiredMethods = autowiredMethods,
            Conditions = [.. type.GetCustomAttributes<ConditionalAttribute>(true)],
            Profiles = [.. type.GetCustomAttributes<ProfileAttribute>(true)],
            PropertySources = [.. type.GetCustomAttributes<PropertySourceAttribute>(true)],
            Aspect = BuildAspect(type),
            ConfigurationPrefix = bindable?.Prefix,
            ConfigurationValidateOnStart = bindable?.ValidateOnStart ?? true,
            ConfigurationIgnoreUnknownFields = bindable?.IgnoreUnknownFields ?? true,
            PostConstruct = FindLifecycleMethod(type, typeof(PostConstructAttribute), type, _diagnostics),
            PreDestroy = FindLifecycleMethod(type, typeof(PreDestroyAttribute), type, _diagnostics),
        };
    }

    /// <summary>查找生命周期方法，并校验签名（无参、非静态）。</summary>
    private static MethodInfo? FindLifecycleMethod(
        Type type,
        Type attributeType,
        Type owner,
        List<SharpBootDiagnostic> diagnostics)
    {
        MethodInfo? found = null;

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (method.GetCustomAttribute(attributeType, inherit: true) is null)
            {
                continue;
            }

            if (method.GetParameters().Length != 0)
            {
                diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.LifecycleMethodInvalid,
                    Message = $"{owner.Name}.{method.Name} 标注了生命周期注解但带参数；生命周期方法必须无参。",
                    Source = owner,
                });
                continue;
            }

            if (found is not null)
            {
                diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.LifecycleMethodInvalid,
                    Message = $"{owner.Name} 有多个生命周期方法（{found.Name} 与 {method.Name}），只能有一个。",
                    Source = owner,
                });
                continue;
            }

            found = method;
        }

        return found;
    }

    /// <summary>构建 <c>[@Bean]</c> 方法产出的注册描述。</summary>
    /// <param name="configurationType">声明该方法的配置类型。</param>
    /// <param name="method">工厂方法。</param>
    /// <returns>组件描述；方法不可注册时返回 <see langword="null"/>。</returns>
    internal ComponentDescriptor? BuildBeanMethod(
        Type configurationType,
        MethodInfo method)
    {
        var bean = method.GetCustomAttribute<BeanAttribute>(false);
        if (bean is null)
        {
            return null;
        }

        var returnType = UnwrapAwaitable(method.ReturnType);
        if (returnType is null)
        {
            _diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.NoPublicConstructor,
                Message = $"[Bean] 方法 {method.Name} 的返回类型为 void，无法注册。",
                Source = configurationType,
            });
            return null;
        }

        var name = bean.Name ?? method.Name;
        var services = new List<ServiceKey>();
        if (bean.Services is { Length: > 0 } explicitServices)
        {
            for (var i = 0; i < explicitServices.Length; i++)
            {
                var serviceName = bean.ServiceNames is { Length: > 0 } names && i < names.Length ? names[i] : null;
                services.Add(ServiceKey.Of(explicitServices[i], serviceName));
            }
        }
        else
        {
            services.Add(ServiceKey.Of(returnType));
        }

        services.Add(ServiceKey.Of(returnType, name));

        if (method.GetCustomAttribute<PrimaryAttribute>(true) is not null)
        {
            services.Add(ServiceKey.Of(returnType, ServiceKey.PrimaryName));
        }

        return new ComponentDescriptor
        {
            ImplementationType = returnType,
            Name = name,
            Source = RegistrationSource.BeanMethod,
            Services = services,
            Lifetime = method.GetCustomAttribute<ScopeAttribute>(true)?.Lifetime ?? bean.Lifetime,
            IsPrimary = method.GetCustomAttribute<PrimaryAttribute>(true) is not null,
            IsLazy = method.GetCustomAttribute<LazyAttribute>(true) is not null,
            Order = method.GetCustomAttribute<OrderAttribute>(true)?.Order ?? 0,
            InitMethod = bean.InitMethod,
            DestroyMethod = bean.DestroyMethod,
            DependsOn = BuildDependsOn(method),
            Conditions = [.. method.GetCustomAttributes<ConditionalAttribute>(true)],
            Profiles = [.. method.GetCustomAttributes<ProfileAttribute>(true)],
            FactoryMethod = method,
            FactoryDeclaringType = configurationType,
        };
    }

    private BeanLifetime ResolveLifetime(
        Type type,
        ComponentAttribute component)
    {
        var scope = type.GetCustomAttribute<ScopeAttribute>(true);
        if (scope is not null)
        {
            return scope.Lifetime;
        }

        return component.Lifetime == BeanLifetime.Singleton && _options.DefaultLifetime != BeanLifetime.Singleton
            ? _options.DefaultLifetime
            : component.Lifetime;
    }

    private List<ServiceKey> BuildServices(
        Type type,
        ComponentAttribute component)
    {
        var name = component.Name ?? ToBeanName(type);
        var keys = new List<ServiceKey>();

        if (_options.IncludeSelfAsService)
        {
            keys.Add(ServiceKey.Of(type));
        }

        if (_options.IncludeInterfacesAsServices)
        {
            foreach (var contract in type.GetInterfaces())
            {
                if (IsExcluded(contract) || !contract.IsPublic)
                {
                    continue;
                }

                keys.Add(ServiceKey.Of(contract));
            }
        }

        if (_options.IncludeBaseClassAsService)
        {
            var baseType = type.BaseType;
            if (baseType is not null && baseType != typeof(object) && !IsExcluded(baseType))
            {
                keys.Add(ServiceKey.Of(baseType));
            }
        }

        // 名称键用于 @Qualifier 按名解析。除实现类型外，还要为每个暴露的服务类型挂上同名键，
        // 否则 [Qualifier("orderRepo")] IRepository 这种「按名 + 按接口」的注入找不到目标。
        var unnamedTypes = keys.Select(static key => key.ServiceType).Distinct().ToList();
        foreach (var serviceType in unnamedTypes)
        {
            keys.Add(ServiceKey.Of(serviceType, name));
        }

        // [Primary] 候选额外挂一个专用键，供激活器在多候选时优先选中。
        if (type.GetCustomAttribute<PrimaryAttribute>(true) is not null)
        {
            foreach (var serviceType in unnamedTypes)
            {
                keys.Add(ServiceKey.Of(serviceType, ServiceKey.PrimaryName));
            }
        }

        return keys.Distinct().ToList();
    }

    private bool IsExcluded(Type type)
        => _options.ExcludedServiceTypes.Contains(type);

    private ConstructorInfo? SelectConstructor(
        Type type)
    {
        var candidates = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (candidates.Length == 0)
        {
            _diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.NoPublicConstructor,
                Message = $"类型 {type.FullName} 没有公开构造器，无法按类型创建；请改用 [Bean] 工厂方法注册。",
                Source = type,
            });
            return null;
        }

        var marked = candidates
            .Where(static c => c.GetCustomAttribute<AutowiredAttribute>(false) is not null)
            .ToArray();

        if (marked.Length > 1)
        {
            _diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.MultipleAutowiredConstructors,
                Message = $"类型 {type.FullName} 有 {marked.Length} 个 [Autowired] 构造器，只能有一个。",
                Source = type,
            });
        }

        if (marked.Length >= 1)
        {
            return marked.OrderByDescending(static c => c.GetParameters().Length).First();
        }

        var ordered = candidates.OrderByDescending(static c => c.GetParameters().Length).ToArray();
        if (ordered.Length > 1
            && ordered[0].GetParameters().Length == ordered[1].GetParameters().Length)
        {
            _diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.AmbiguousConstructor,
                Message = $"类型 {type.FullName} 有多个参数数量相同的构造器，已选用 {ordered[0]}；建议标注 [Autowired]。",
                Source = type,
            });
        }

        return ordered[0];
    }

    private void CollectMemberInjectionPoints(
        Type type,
        List<InjectionPoint> sink)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        foreach (var property in type.GetProperties(flags))
        {
            var marker = ReadMarker(property);
            var value = property.GetCustomAttribute<ValueAttribute>(true);
            if (!marker.IsInjection && value is null)
            {
                continue;
            }

            if (!property.CanWrite || property.SetMethod is null)
            {
                _diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Warning,
                    Code = DiagnosticCodes.InjectionTargetNotWritable,
                    Message = $"属性 {type.Name}.{property.Name} 不可写，注入被忽略。",
                    Source = type,
                });
                continue;
            }

            sink.Add(new InjectionPoint
            {
                Kind = InjectionKind.Property,
                Member = property,
                TargetType = property.PropertyType,
                DisplayName = $"{type.Name}.{property.Name}",
                Required = ResolveRequirement(marker, value),
                Qualifier = ResolveQualifier(marker, property.Name),
                ValueText = value?.Text,
                ValueDefault = value?.DefaultValue,
                IgnoreUnresolvablePlaceholders = value?.IgnoreUnresolvablePlaceholders ?? false,
                EnvironmentVariableMode = value?.EnvironmentVariableMode ?? EnvironmentVariableMode.Fallback,
                IsLazy = property.GetCustomAttribute<LazyAttribute>(true) is not null,
            });
        }

        foreach (var field in type.GetFields(flags))
        {
            var marker = ReadMarker(field);
            var value = field.GetCustomAttribute<ValueAttribute>(true);
            if (!marker.IsInjection && value is null)
            {
                continue;
            }

            if (field.IsInitOnly)
            {
                _diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Warning,
                    Code = DiagnosticCodes.InjectionTargetNotWritable,
                    Message = $"字段 {type.Name}.{field.Name} 为只读，注入被忽略。",
                    Source = type,
                });
                continue;
            }

            sink.Add(new InjectionPoint
            {
                Kind = InjectionKind.Field,
                Member = field,
                TargetType = field.FieldType,
                DisplayName = $"{type.Name}.{field.Name}",
                Required = ResolveRequirement(marker, value),
                Qualifier = ResolveQualifier(marker, field.Name),
                ValueText = value?.Text,
                ValueDefault = value?.DefaultValue,
                IgnoreUnresolvablePlaceholders = value?.IgnoreUnresolvablePlaceholders ?? false,
                EnvironmentVariableMode = value?.EnvironmentVariableMode ?? EnvironmentVariableMode.Fallback,
                IsLazy = field.GetCustomAttribute<LazyAttribute>(true) is not null,
            });
        }
    }

    private List<AutowiredMethodDescriptor> CollectAutowiredMethods(
        Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;

        var result = new List<AutowiredMethodDescriptor>();
        foreach (var method in type.GetMethods(flags))
        {
            if (!ReadMarker(method).IsInjection)
            {
                continue;
            }

            var parameters = method.GetParameters()
                .Select(parameter => CreateParameterInjectionPoint(type, method, parameter))
                .ToList();

            result.Add(new AutowiredMethodDescriptor { Method = method, Parameters = parameters });
        }

        return result;
    }

    private InjectionPoint CreateParameterInjectionPoint(
        Type owner,
        MemberInfo member,
        ParameterInfo parameter)
    {
        var marker = ReadMarker(parameter);
        var value = parameter.GetCustomAttribute<ValueAttribute>(true);

        var required = value is not null
            ? !value.IgnoreUnresolvablePlaceholders && value.DefaultValue is null
            : marker.IsInjection
                ? marker.Required
                : !parameter.HasDefaultValue;

        return new InjectionPoint
        {
            Kind = member is ConstructorInfo ? InjectionKind.ConstructorParameter : InjectionKind.MethodParameter,
            Member = member,
            Parameter = parameter,
            TargetType = parameter.ParameterType,
            DisplayName = $"{owner.Name}.{MemberName(member)}({parameter.Name})",
            Required = required,
            Qualifier = ResolveQualifier(marker, parameter.Name),
            ValueText = value?.Text,
            ValueDefault = value?.DefaultValue,
            IgnoreUnresolvablePlaceholders = value?.IgnoreUnresolvablePlaceholders ?? false,
            EnvironmentVariableMode = value?.EnvironmentVariableMode ?? EnvironmentVariableMode.Fallback,
            IsLazy = parameter.GetCustomAttribute<LazyAttribute>(true) is not null,
        };
    }

    /// <summary>注入标记的解析结果：三种注入注解语义等价，名称限定可由两种注解给出。</summary>
    private readonly record struct InjectionMarker(bool IsInjection, bool Required, string? Qualifier, bool IsResource);

    private static InjectionMarker ReadMarker(MemberInfo member) => ReadMarker(member.GetCustomAttributes(true));

    private static InjectionMarker ReadMarker(ParameterInfo parameter) => ReadMarker(parameter.GetCustomAttributes(true));

    private static InjectionMarker ReadMarker(object[] attributes)
    {
        var isInjection = false;
        var required = true;
        string? qualifier = null;
        var isResource = false;

        foreach (var attribute in attributes)
        {
            switch (attribute)
            {
                case AutowiredAttribute autowired:
                    isInjection = true;
                    required = autowired.Required;
                    break;
                case InjectAttribute inject:
                    isInjection = true;
                    required = inject.Required;
                    break;
                case ResourceAttribute resource:
                    isInjection = true;
                    required = resource.Required;
                    qualifier ??= resource.Name;
                    isResource = true;
                    break;
                case QualifierAttribute qualifierAttribute:
                    qualifier ??= qualifierAttribute.Name;
                    break;
                case NamedAttribute named:
                    qualifier ??= named.Value;
                    break;
            }
        }

        return new InjectionMarker(isInjection, required, qualifier, isResource);
    }

    /// <summary>
    /// 成员的显示名。构造器的 <see cref="MemberInfo.Name"/> 是 <c>.ctor</c>，
    /// 直接拼进显示名会得到 <c>Foo..ctor(x)</c>，因此统一换成类型名。
    /// </summary>
    private static string MemberName(MemberInfo member)
        => member is ConstructorInfo ? member.DeclaringType?.Name ?? "ctor" : member.Name;

    /// <summary>
    /// 解析限定名。<c>[Resource]</c> 未显式给名称时，按 JSR-250 取成员名作为默认名称。
    /// </summary>
    private static string? ResolveQualifier(InjectionMarker marker, string? memberName)
        => marker.Qualifier ?? (marker.IsResource ? memberName : null);

    private static bool ResolveRequirement(InjectionMarker marker, ValueAttribute? value)
    {
        if (value is not null)
        {
            return !value.IgnoreUnresolvablePlaceholders && value.DefaultValue is null;
        }

        return marker.Required;
    }

    private static IReadOnlyList<ServiceKey> BuildDependsOn(MemberInfo member)
    {
        var keys = new List<ServiceKey>();
        foreach (var dependsOn in member.GetCustomAttributes<DependsOnAttribute>(true))
        {
            foreach (var type in dependsOn.Types)
            {
                keys.Add(ServiceKey.Of(type));
            }
        }

        return keys;
    }

    private AspectDescriptor? BuildAspect(
        Type type)
    {
        var aspect = type.GetCustomAttribute<AspectAttribute>(true);
        if (aspect is null)
        {
            return null;
        }

        var adviceMethods = new List<(AdviceAttribute Advice, MethodInfo Method)>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            AddIfAdvice<BeforeAttribute>(method, adviceMethods);
            AddIfAdvice<AroundAttribute>(method, adviceMethods);
            AddIfAdvice<AfterAttribute>(method, adviceMethods);
            AddIfAdvice<AfterReturningAttribute>(method, adviceMethods);
            AddIfAdvice<AfterThrowingAttribute>(method, adviceMethods);
        }

        var pointcuts = new List<PointcutDescriptor>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var methodOrder = method.GetCustomAttribute<OrderAttribute>(true)?.Order;
            foreach (var pointcut in method.GetCustomAttributes<PointcutAttribute>(false))
            {
                var group = pointcut.GroupName ?? string.Empty;
                pointcuts.Add(new PointcutDescriptor
                {
                    Pointcut = pointcut,
                    Order = methodOrder ?? pointcut.Order,
                    Before = FindAdvice<BeforeAttribute>(adviceMethods, group),
                    Around = FindAdvice<AroundAttribute>(adviceMethods, group),
                    After = FindAdvice<AfterAttribute>(adviceMethods, group),
                    AfterReturning = FindAdvice<AfterReturningAttribute>(adviceMethods, group),
                    AfterThrowing = FindAdvice<AfterThrowingAttribute>(adviceMethods, group),
                });
            }
        }

        return new AspectDescriptor
        {
            AspectType = type,
            Order = aspect.Order,
            Pointcuts = pointcuts,
        };
    }

    private static void AddIfAdvice<T>(MethodInfo method, List<(AdviceAttribute Advice, MethodInfo Method)> sink)
        where T : AdviceAttribute
    {
        var advice = method.GetCustomAttribute<T>(false);
        if (advice is not null)
        {
            sink.Add((advice, method));
        }
    }

    private static MethodInfo? FindAdvice<T>(
        List<(AdviceAttribute Advice, MethodInfo Method)> methods,
        string group)
        where T : AdviceAttribute
        => methods
            .Where(m => m.Advice is T)
            .Where(m => (m.Advice.GroupName ?? string.Empty) == group)
            .Select(m => m.Method)
            .FirstOrDefault();

    /// <summary>把 <c>Task&lt;T&gt;</c> 一类可等待类型解开为 <c>T</c>。</summary>
    /// <param name="type">方法返回类型。</param>
    /// <returns>实际注册类型；<c>void</c> 时返回 <see langword="null"/>。</returns>
    internal static Type? UnwrapAwaitable(Type type)
    {
        if (type == typeof(void))
        {
            return null;
        }

        if (!type.IsGenericType)
        {
            return type;
        }

        var definition = type.GetGenericTypeDefinition();
        if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
        {
            return type.GetGenericArguments()[0];
        }

        return type;
    }

    /// <summary>按 Spring 的约定把类型名转成小驼峰 bean 名。</summary>
    /// <param name="type">组件类型。</param>
    /// <returns>bean 名。</returns>
    internal static string ToBeanName(Type type)
    {
        var name = type.Name;
        var backtick = name.IndexOf('`', StringComparison.Ordinal);
        if (backtick > 0)
        {
            name = name[..backtick];
        }

        if (name.Length == 0)
        {
            return name;
        }

        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
