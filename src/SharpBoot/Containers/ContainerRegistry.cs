using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 原生后端的注册表：服务键 → 注册声明、服务类型 → 无名注册（按登记顺序）。
/// </summary>
/// <remarks>
/// <para>
/// 注册期就要能回答 <see cref="IBeanRegistry.IsRegistered"/> 与
/// <see cref="IBeanRegistry.CountRegistrations"/>（条件装配依赖它），
/// 因此索引在 <see cref="Add"/> 时增量维护，不等到 <c>Build</c>。
/// </para>
/// <para>
/// 无名键采用「后者覆盖」：同一服务类型多次无名注册时，按类型解析得到最后一个，
/// 与 MS.DI 的 <c>GetService</c>、以及宿主桥接的既有语义一致。
/// 集合解析走 <see cref="UnnamedOf"/>，顺序仍是登记顺序。
/// </para>
/// </remarks>
internal sealed class ContainerRegistry
{
    private readonly Dictionary<ServiceKey, BeanRegistration> _byKey = [];
    private readonly Dictionary<Type, List<BeanRegistration>> _unnamedByType = [];
    private readonly Dictionary<ServiceKey, BeanRegistration> _openGenerics = [];
    private readonly List<ServiceKey> _namedKeys = [];

    /// <summary>登记一条注册。</summary>
    /// <param name="registration">注册声明。</param>
    internal void Add(BeanRegistration registration)
    {
        foreach (var service in registration.Services)
        {
            if (registration.IsOpenGeneric)
            {
                // 开放泛型按泛型定义登记，解析时再用闭合键回查。
                _openGenerics[service] = registration;
                continue;
            }

            _byKey[service] = registration;

            if (service.Name is null)
            {
                if (!_unnamedByType.TryGetValue(service.ServiceType, out var list))
                {
                    list = [];
                    _unnamedByType[service.ServiceType] = list;
                }

                list.Add(registration);
            }
            else if (service.Name != ServiceKey.PrimaryName)
            {
                _namedKeys.Add(service);
            }
        }
    }

    /// <summary>按服务键查找注册；构造泛型会回退到开放泛型定义。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>注册声明；未登记时返回 <see langword="null"/>。</returns>
    internal BeanRegistration? Find(ServiceKey key)
    {
        if (_byKey.TryGetValue(key, out var registration))
        {
            return registration;
        }

        return FindOpenGeneric(key);
    }

    /// <summary>把构造泛型键回退到开放泛型定义。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>开放泛型注册；不是构造泛型或没有对应定义时返回 <see langword="null"/>。</returns>
    private BeanRegistration? FindOpenGeneric(ServiceKey key)
    {
        var serviceType = key.ServiceType;
        if (!serviceType.IsConstructedGenericType)
        {
            return null;
        }

        var definition = serviceType.GetGenericTypeDefinition();
        return _openGenerics.TryGetValue(new ServiceKey(definition, key.Name), out var open) ? open : null;
    }

    /// <summary>判断服务键是否已登记。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>已登记返回 <see langword="true"/>。</returns>
    /// <remarks>闭合泛型按开放泛型定义判定，与 <see cref="Find"/> 保持一致。</remarks>
    internal bool IsRegistered(ServiceKey key)
        => _byKey.ContainsKey(key) || FindOpenGeneric(key) is not null;

    /// <summary>统计指定服务类型的无名注册条数。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>注册条数；同一条注册向多个接口暴露时只计一次。</returns>
    internal int CountUnnamed(Type serviceType)
    {
        if (_unnamedByType.TryGetValue(serviceType, out var list))
        {
            return list.Count;
        }

        // 开放泛型注册覆盖它的每个闭合形态，计数必须一致，
        // 否则条件装配会把它当成「没有候选择」。
        return FindOpenGeneric(new ServiceKey(serviceType, null)) is null ? 0 : 1;
    }

    /// <summary>取指定服务类型的全部无名注册，按登记顺序。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>注册列表；没有时为空。</returns>
    internal IReadOnlyList<BeanRegistration> UnnamedOf(Type serviceType)
    {
        if (_unnamedByType.TryGetValue(serviceType, out var list))
        {
            return list;
        }

        return FindOpenGeneric(new ServiceKey(serviceType, null)) is { } open ? [open] : [];
    }

    /// <summary>取指定服务类型的全部具名键（不含 <c>[Primary]</c> 专用键）。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>具名服务键。</returns>
    internal IEnumerable<ServiceKey> NamedOf(Type serviceType)
        => _namedKeys.Where(key => key.ServiceType == serviceType);

    /// <summary>按名称查找服务键，不限定服务类型（供表达式里的 <c>@bean</c> 使用）。</summary>
    /// <param name="name">Bean 名称。</param>
    /// <returns>第一个匹配的服务键；没有时返回 <see langword="null"/>。</returns>
    internal ServiceKey? FindKeyByName(string name)
    {
        foreach (var key in _namedKeys)
        {
            if (string.Equals(key.Name, name, StringComparison.Ordinal))
            {
                return key;
            }
        }

        return null;
    }
}
