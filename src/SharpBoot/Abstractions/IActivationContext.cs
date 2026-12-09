namespace SharpBoot.Abstractions;

/// <summary>
/// 一次 Bean 激活过程的上下文，供反射构造、注入与工厂方法使用。
/// </summary>
public interface IActivationContext
{
    /// <summary>发起本次激活的容器。</summary>
    IContainer Container { get; }

    /// <summary>发起本次激活的作用域；根容器直接解析时为 <see langword="null"/>。</summary>
    IServiceScope? Scope { get; }

    /// <summary>实际被激活的实现类型。</summary>
    Type ImplementationType { get; }

    /// <summary>本次激活对应的服务键。</summary>
    ServiceKey RequestedService { get; }

    /// <summary>按服务键解析依赖。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>解析到的实例。</returns>
    object Resolve(ServiceKey key);

    /// <summary>按服务键解析依赖，找不到时返回 <see langword="null"/>。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>实例，或 <see langword="null"/>。</returns>
    object? ResolveOptional(ServiceKey key);
}
