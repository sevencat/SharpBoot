namespace SharpBoot.Abstractions;

/// <summary>
/// 注册期可查询的注册表视图，用于条件装配（<c>@ConditionalOnBean</c> 等）。
/// </summary>
public interface IBeanRegistry
{
    /// <summary>判断服务是否已注册。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>已注册返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 该方法在注册阶段被调用，结果只反映「调用时刻之前」的注册，
    /// 因此条件求值必须按稳定顺序进行，见 docs/decisions.md §8。
    /// </remarks>
    bool IsRegistered(ServiceKey key);

    /// <summary>统计指定服务类型（不含名称）的已登记注册数量。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>注册条数，用于 <c>@ConditionalOnSingleCandidate</c> 之类的判断。</returns>
    /// <remarks>统计的是注册条数而非服务键条数：同一条注册向多个接口暴露时只计一次。</remarks>
    int CountRegistrations(Type serviceType);
}

/// <summary>
/// 容器后端契约。SharpBoot 的全部容器交互都收敛到这一个接口。
/// </summary>
/// <remarks>
/// 禁止在公开 API 的签名中出现任何具体容器类型，这是后端可替换与 ILRepack 内嵌的前提。
/// </remarks>
public interface IContainerBackend : IBeanRegistry
{
    /// <summary>后端名称，用于诊断输出，例如 <c>Autofac</c>。</summary>
    string Name { get; }

    /// <summary>是否支持开放泛型注册。</summary>
    bool SupportsOpenGenerics { get; }

    /// <summary>登记一条注册声明。须在 <see cref="Build"/> 之前调用。</summary>
    /// <param name="registration">注册声明。</param>
    void Register(BeanRegistration registration);

    /// <summary>构建容器。调用后不应再登记新的注册。</summary>
    /// <returns>可解析的容器。</returns>
    IContainer Build();
}
