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
    private readonly Dictionary<Type, string> _lastNames;
    private readonly HashSet<(Type ServiceType, string Name)> _keyed;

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

        // 无名注册：每条描述符一个注册，同一服务类型多条时额外给最后一条挂「最后注册」名称键。
        foreach (var group in services.Where(static d => !d.IsKeyedService).GroupBy(static d => d.ServiceType))
        {
            var descriptors = group.ToList();
            for (var i = 0; i < descriptors.Count; i++)
            {
                var keys = new List<ServiceKey> { ServiceKey.Of(group.Key) };
                if (i == descriptors.Count - 1 && index._lastNames.TryGetValue(group.Key, out var lastName))
                {
                    keys.Add(ServiceKey.Of(group.Key, lastName));
                }

                registrations.Add(Create(descriptors[i], keys, index));
            }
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

    /// <summary>判断某服务类型是否有多条注册（因此需要「最后注册」语义）。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <param name="name">「最后注册」使用的名称键。</param>
    /// <returns>有多注册返回 <see langword="true"/>。</returns>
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
            if (descriptor.KeyedImplementationFactory is not { } keyedFactory)
            {
                return null;
            }

            var key = descriptor.ServiceKey;
            return context => keyedFactory(ScopedProvider(context, index), key!);
        }

        if (descriptor.ImplementationFactory is { } factory)
        {
            return context => factory(ScopedProvider(context, index));
        }

        return null;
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
