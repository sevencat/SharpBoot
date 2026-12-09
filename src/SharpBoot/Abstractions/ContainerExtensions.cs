namespace SharpBoot.Abstractions;

/// <summary>
/// 解析容器参数化的便捷扩展，避免每个调用点重复构造 <see cref="ServiceKey"/>。
/// </summary>
public static class ContainerExtensions
{
    /// <summary>按类型解析实例。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="container">容器。</param>
    /// <returns>解析到的实例。</returns>
    public static TService Resolve<TService>(this IContainer container)
        => (TService)container.Resolve(ServiceKey.Of<TService>());

    /// <summary>按类型与名称解析实例。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="container">容器。</param>
    /// <param name="name">服务名称。</param>
    /// <returns>解析到的实例。</returns>
    public static TService Resolve<TService>(this IContainer container, string name)
        => (TService)container.Resolve(ServiceKey.Of<TService>(name));

    /// <summary>按类型解析实例，找不到时返回默认值。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="container">容器。</param>
    /// <returns>实例，或 <see langword="default"/>。</returns>
    public static TService? ResolveOptional<TService>(this IContainer container)
    {
        var instance = container.ResolveOptional(ServiceKey.Of<TService>());
        return instance is null ? default : (TService)instance;
    }

    /// <summary>解析指定类型的全部注册。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="container">容器。</param>
    /// <returns>实例列表。</returns>
    public static IReadOnlyList<TService> ResolveAll<TService>(this IContainer container)
    {
        var instances = container.ResolveAll(typeof(TService));
        var result = new TService[instances.Count];
        for (var i = 0; i < instances.Count; i++)
        {
            result[i] = (TService)instances[i];
        }

        return result;
    }

    /// <summary>
    /// 按「Bean 名称 → 实例」解析指定类型的全部具名注册。
    /// </summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="container">容器。</param>
    /// <returns>名称到实例的映射；没有具名注册时为空字典。</returns>
    /// <remarks>对应 Spring 的 <c>Map&lt;String, T&gt;</c> 注入。</remarks>
    public static IReadOnlyDictionary<string, TService> ResolveAllNamed<TService>(this IContainer container)
    {
        var instances = container.ResolveAllNamed(typeof(TService));
        var result = new Dictionary<string, TService>(instances.Count, StringComparer.Ordinal);
        foreach (var pair in instances)
        {
            result[pair.Key] = (TService)pair.Value;
        }

        return result;
    }
}
