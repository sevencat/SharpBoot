namespace SharpBoot.Abstractions;

/// <summary>
/// Bean 的生命周期，语义对齐 Spring 的 scope。
/// </summary>
public enum BeanLifetime
{
    /// <summary>
    /// 容器内唯一实例。这是默认值，且默认在容器构建完成后即时创建（eager）。
    /// </summary>
    Singleton = 0,

    /// <summary>
    /// 每次解析都创建新实例。
    /// </summary>
    Prototype = 1,

    /// <summary>
    /// 每个服务作用域内唯一实例。
    /// </summary>
    Scoped = 2,
}
