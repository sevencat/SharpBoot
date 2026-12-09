using SharpBoot.Abstractions;

namespace SharpBoot.DryIoc;

/// <summary>
/// 注册期建立的索引，供容器视图在不接触 DryIoc 注册表的情况下回答
/// 「某服务是否已注册」「某类型有几个实现」「某名称指向哪个类型」。
/// </summary>
/// <remarks>
/// <para>
/// 为什么不让视图直接查容器：
/// </para>
/// <list type="bullet">
/// <item>DryIoc 的 <c>IsRegistered</c> 挂在 <c>IRegistrator</c> 上，子作用域拿不到；</item>
/// <item>用 <c>ResolveMany</c> 统计数量会<strong>真的创建实例</strong>，
/// 对单例来说等于把所有单例提前实例化，副作用严重。</item>
/// </list>
/// <para>
/// 因此索引在注册阶段一次性建好，运行期只读，与 Autofac 后端「只查自有登记」的做法一致。
/// </para>
/// </remarks>
internal sealed class DryIocRegistryIndex
{
    private readonly HashSet<ServiceKey> _keys;
    private readonly Dictionary<string, Type> _nameToType;
    private readonly Dictionary<Type, int> _counts;
    private readonly Dictionary<Type, List<object>> _collectionKeys;
    private readonly Dictionary<int, Dictionary<Type, object>> _markers;
    private readonly HashSet<Type> _scopedTypes;
    private readonly Dictionary<Type, List<string>> _namesByType;

    internal DryIocRegistryIndex(IReadOnlyList<BeanRegistration> registrations)
    {
        _keys = [];
        _nameToType = new Dictionary<string, Type>(StringComparer.Ordinal);
        _counts = [];
        _collectionKeys = [];
        _markers = [];
        _scopedTypes = [];
        _namesByType = [];

        for (var ordinal = 0; ordinal < registrations.Count; ordinal++)
        {
            var registration = registrations[ordinal];
            var counted = new HashSet<Type>();
            Dictionary<Type, object>? markers = null;

            // Scoped 服务类型：供「从根容器解析 Scoped 必须失败」的拦截使用。
            if (registration.Lifetime == BeanLifetime.Scoped)
            {
                foreach (var service in registration.Services)
                {
                    _scopedTypes.Add(service.ServiceType);
                }
            }

            foreach (var service in registration.Services)
            {
                _keys.Add(service);

                if (service.Name is not null)
                {
                    // 同名多类型时保留第一个，与 Autofac 后端的「先登记者优先」一致。
                    _nameToType.TryAdd(service.Name, service.ServiceType);

                    // 具名键按类型归类：供「名称 → 实例」映射使用，排除 [Primary] 的专用键。
                    if (!string.Equals(service.Name, ServiceKey.PrimaryName, StringComparison.Ordinal))
                    {
                        if (!_namesByType.TryGetValue(service.ServiceType, out var names))
                        {
                            names = [];
                            _namesByType.Add(service.ServiceType, names);
                        }

                        if (!names.Contains(service.Name, StringComparer.Ordinal))
                        {
                            names.Add(service.Name);
                        }
                    }
                }

                if (service.Name is null && counted.Add(service.ServiceType))
                {
                    _counts[service.ServiceType] = _counts.GetValueOrDefault(service.ServiceType) + 1;

                    // 无名注册额外分配一个集合解析键：DryIoc 的集合包装器会把命名注册也收进来，
                    // 而 Autofac 只收无名注册。按该键逐项解析才能得到与 Autofac 一致的结果。
                    var marker = new object();
                    markers ??= [];
                    markers.Add(service.ServiceType, marker);

                    if (!_collectionKeys.TryGetValue(service.ServiceType, out var keys))
                    {
                        keys = [];
                        _collectionKeys.Add(service.ServiceType, keys);
                    }

                    keys.Add(marker);
                }
            }

            if (markers is not null)
            {
                _markers.Add(ordinal, markers);
            }
        }
    }

    /// <summary>名称到服务类型的映射。</summary>
    internal IReadOnlyDictionary<string, Type> NameToType => _nameToType;

    /// <summary>判断服务键是否已登记。</summary>
    internal bool Contains(ServiceKey key) => _keys.Contains(key);

    /// <summary>统计指定服务类型的无名注册条数。</summary>
    internal int Count(Type serviceType) => _counts.GetValueOrDefault(serviceType);

    /// <summary>判断该服务类型是否登记为 Scoped。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>是 Scoped 返回 <see langword="true"/>。</returns>
    internal bool IsScoped(Type serviceType) => _scopedTypes.Contains(serviceType);

    /// <summary>取某服务类型的全部具名键（不含 <c>[Primary]</c> 专用键）。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>名称列表；没有具名注册时为空。</returns>
    internal IReadOnlyList<string> Names(Type serviceType)
        => _namesByType.TryGetValue(serviceType, out var names) ? names : [];

    /// <summary>取某服务类型的全部无名注册所用的集合解析键，按登记顺序排列。</summary>
    /// <remarks>
    /// 闭合泛型还会带上其开放泛型定义的键：开放泛型注册只能按定义类型登记，
    /// 但集合解析拿到的是闭合类型，需要把它们合并进来。
    /// </remarks>
    internal IReadOnlyList<object> CollectionKeys(Type serviceType)
    {
        _collectionKeys.TryGetValue(serviceType, out var direct);

        List<object>? open = null;
        if (serviceType.IsConstructedGenericType)
        {
            _collectionKeys.TryGetValue(serviceType.GetGenericTypeDefinition(), out open);
        }

        if (direct is null)
        {
            return open ?? [];
        }

        return open is null ? direct : [.. direct, .. open];
    }

    /// <summary>取指定注册为某服务类型分配的无名集合键；该注册没有无名键时返回 <see langword="null"/>。</summary>
    /// <param name="registrationOrdinal">注册在 <see cref="BeanRegistration"/> 列表中的序号。</param>
    /// <param name="serviceType">服务类型。</param>
    internal object? MarkerFor(int registrationOrdinal, Type serviceType)
        => _markers.TryGetValue(registrationOrdinal, out var markers)
            && markers.TryGetValue(serviceType, out var marker)
                ? marker
                : null;
}
