using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;

namespace SharpBoot.Host;

/// <summary>
/// 注册期索引：回答「某类型是否有注册」「某类型最后一次注册用了哪个名称」。
/// </summary>
/// <remarks>
/// 与两个容器的索引不同，这里不需要查询后端：数据来源就是 <c>IServiceCollection</c>，
/// 在构建时一次性算出，运行期只读。
/// </remarks>
internal sealed class SharpBootServiceIndex
{
    private readonly HashSet<Type> _serviceTypes;
    private readonly Dictionary<Type, string> _lastNames;    private readonly HashSet<(Type ServiceType, string Name)> _keyed;

    private SharpBootServiceIndex(
        HashSet<Type> serviceTypes,
        Dictionary<Type, string> lastNames,
        HashSet<(Type ServiceType, string Name)> keyed)
    {
        _serviceTypes = serviceTypes;
        _lastNames = lastNames;
        _keyed = keyed;
    }

    /// <summary>从服务集合构建索引。</summary>
    /// <param name="services">服务集合。</param>
    /// <returns>索引。</returns>
    internal static SharpBootServiceIndex Create(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var serviceTypes = new HashSet<Type>();
        var keyed = new HashSet<(Type, string)>();

        foreach (var descriptor in services)
        {
            serviceTypes.Add(descriptor.ServiceType);

            if (descriptor.IsKeyedService)
            {
                keyed.Add((descriptor.ServiceType, KeyName(descriptor)));
            }
        }

        var lastNames = new Dictionary<Type, string>();
        foreach (var group in services.Where(static d => !d.IsKeyedService).GroupBy(static d => d.ServiceType))
        {
            // 只有多注册才需要「最后注册」名称键：单注册直接按类型解析即可。
            if (group.Skip(1).Any())
            {
                lastNames[group.Key] = LastName(group.Key);
            }
        }

        return new SharpBootServiceIndex(serviceTypes, lastNames, keyed);
    }

    /// <summary>把服务集合映射成注册声明。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="index">对应的索引，供工厂创建作用域内的服务提供者。</param>
    /// <returns>注册声明，顺序与描述符顺序一致。</returns>
    internal static IReadOnlyList<BeanRegistration> Map(
        IServiceCollection services,
        SharpBootServiceIndex index)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(index);

        var registrations = new List<BeanRegistration>(services.Count);

        // 无名注册：每条描述符一个注册。
        // 同一服务类型的多条注册不再额外挂「最后注册」名称键——那会让 DryIoc 的
        // IEnumerable<T> 收集到重复项（真实症状：Options 配置器被执行两次而抛重复键）。
        // 「单个解析返回最后注册」由 SharpBootServiceProvider 取集合末项实现。
        foreach (var descriptor in services.Where(static d => !d.IsKeyedService))
        {
            registrations.Add(Create(descriptor, [ServiceKey.Of(descriptor.ServiceType)], index));
        }

        // 带键注册：键字符串转成名称键，语义与 [Qualifier] 一致。
        foreach (var descriptor in services.Where(static d => d.IsKeyedService))
        {
            registrations.Add(Create(
                descriptor,
                [ServiceKey.Of(descriptor.ServiceType, KeyName(descriptor))],
                index));
        }

        return registrations;
    }

    /// <summary>判断某类型是否有注册（含开放泛型定义与 <c>IEnumerable&lt;T&gt;</c>）。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>有注册返回 <see langword="true"/>。</returns>
    internal bool IsService(Type serviceType)
    {
        if (_serviceTypes.Contains(serviceType))
        {
            return true;
        }

        if (serviceType.IsConstructedGenericType
            && _serviceTypes.Contains(serviceType.GetGenericTypeDefinition()))
        {
            return true;
        }

        if (serviceType.IsConstructedGenericType
            && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return IsService(serviceType.GetGenericArguments()[0]);
        }

        return false;
    }

    /// <summary>判断某服务类型是否有多条注册（决定「单个解析取最后一个」语义）。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <param name="name">保留的占位输出，调用方应忽略其内容。</param>
    /// <returns>有多注册返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 早先这里返回一个「最后注册」的专用名称键，但那会让容器把它当成额外的一次注册，
    /// 从而在 <c>IEnumerable&lt;T&gt;</c> 里出现重复项（DryIoc 的集合包装器会收带 key 的注册）。
    /// 现在只作为布尔判断使用，具体取末项由提供者完成。
    /// </remarks>
    internal bool TryGetLastName(Type serviceType, out string name)
        => _lastNames.TryGetValue(serviceType, out name!);

    /// <summary>判断某带键注册是否存在。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <param name="name">名称键。</param>
    /// <returns>存在返回 <see langword="true"/>。</returns>
    internal bool IsKeyedService(Type serviceType, string name) => _keyed.Contains((serviceType, name));

    /// <summary>服务类型与名称组合的内部名称键。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>名称键。</returns>
    internal static string LastName(Type serviceType)
        => SharpBootContainerBuilder.LastRegistrationName + ":" + serviceType.FullName;

    private static BeanRegistration Create(
        ServiceDescriptor descriptor,
        IReadOnlyList<ServiceKey> keys,
        SharpBootServiceIndex index)
    {
        var lifetime = descriptor.Lifetime switch
        {
            ServiceLifetime.Singleton => BeanLifetime.Singleton,
            ServiceLifetime.Scoped => BeanLifetime.Scoped,
            _ => BeanLifetime.Prototype,
        };

        // 实现类型：实例注册用运行时类型，工厂注册用服务类型（工厂返回值才是真实类型）。
        var implementationType = descriptor.ImplementationInstance?.GetType()
            ?? (descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType)
            ?? descriptor.ServiceType;

        var isOpenGeneric = implementationType.IsGenericTypeDefinition;

        return new BeanRegistration
        {
            ImplementationType = implementationType,
            Services = keys,
            Lifetime = lifetime,
            IsOpenGeneric = isOpenGeneric,
            DiagnosticName = $"{descriptor.ServiceType.Name}（IServiceCollection）",

            // 开放泛型由后端自行闭合构造，工厂无法参与；其余三种来源都要走工厂。
            Factory = isOpenGeneric ? null : CreateFactory(descriptor, index),
        };
    }

    private static BeanFactoryDelegate? CreateFactory(
        ServiceDescriptor descriptor,
        SharpBootServiceIndex index)
    {
        if (descriptor.ImplementationInstance is { } instance)
        {
            return _ => instance;
        }

        if (descriptor.IsKeyedService)
        {
            var key = descriptor.ServiceKey;

            if (descriptor.KeyedImplementationFactory is { } keyedFactory)
            {
                return context => keyedFactory(ScopedProvider(context, index), key!);
            }

            // KeyedImplementationType：与下面的 ImplementationType 同理交给 ActivatorUtilities 构造。
            // 差别只在「服务键」也要参与构造：AddKeyedSingleton<TService>(key) 这类注册的实现类型
            // 常把键声明成 [ServiceKey] 参数（例如 AddOpenApi() 的 OpenApiDocumentService(string documentName)）。
            // ActivatorUtilities 不认 [ServiceKey]（它是 MS.DI 调用点工厂的约定），所以这里显式把键
            // 当实参传进去；没有该参数时不要传，否则它会因为「多余的实参」直接报错。
            if (descriptor.KeyedImplementationType is { } keyedImplementationType)
            {
                var takesKey = RequiresServiceKey(keyedImplementationType);
                return context => takesKey
                    ? ActivatorUtilities.CreateInstance(ScopedProvider(context, index), keyedImplementationType, key!)
                    : ActivatorUtilities.CreateInstance(ScopedProvider(context, index), keyedImplementationType);
            }

            return null;
        }

        if (descriptor.ImplementationFactory is { } factory)
        {
            return context => factory(ScopedProvider(context, index));
        }

        // ImplementationType：交给 MS.DI 自己的 ActivatorUtilities 构造，而不是引擎的反射构造。
        // 原因：框架服务有大量重载与可选参数（LoggerFactory、OptionsFactory<> 等），
        // ActivatorUtilities 的「选可解析参数最多的构造器 + 可选参数留空」是它们的既定依赖，
        // 用自家激活器复刻既脆弱又容易踩空（例如 IEnumerable<T> 传 null 导致框架内部 NRE）。
        return descriptor.ImplementationType is { } implementationType
            ? context => ActivatorUtilities.CreateInstance(ScopedProvider(context, index), implementationType)
            : null;
    }

    /// <summary>判断实现类型的某个构造函数是否需要由服务键提供参数。</summary>
    /// <param name="implementationType">实现类型。</param>
    /// <returns>存在 <c>[ServiceKey]</c> 参数返回 <see langword="true"/>。</returns>
    private static bool RequiresServiceKey(Type implementationType)
    {
        foreach (var constructor in implementationType.GetConstructors())
        {
            foreach (var parameter in constructor.GetParameters())
            {
                if (parameter.IsDefined(typeof(ServiceKeyAttribute), inherit: false))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>为工厂委托构造「当前作用域」的服务提供者。</summary>
    private static IServiceProvider ScopedProvider(IActivationContext context, SharpBootServiceIndex index)
        => new SharpBootServiceProvider(context.Container, index, ownsApplication: false);

    /// <summary>把带键注册的键转成名称键。</summary>
    private static string KeyName(ServiceDescriptor descriptor)
    {
        var key = descriptor.ServiceKey;
        return key as string ?? throw new NotSupportedException(
            $"{descriptor.ServiceType.Name} 使用了非字符串键 {key?.GetType().Name ?? "<null>"}："
            + "SharpBoot 按名称解析，键必须是字符串。");
    }
}
