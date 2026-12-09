namespace SharpBoot.Abstractions;

/// <summary>
/// Bean 后置处理器：在实例完成注入后、初始化回调前后介入。
/// </summary>
/// <remarks>
/// <para>
/// 用途是「批量地改所有 Bean」，例如统一代理、统一注入审计字段。
/// 实现类本身也是 Bean，但<b>不会被自己处理</b>，避免无限递归。
/// </para>
/// <para>
/// 与 Spring 的命名对齐（<c>BeanPostProcessor</c>），方法名改成更明确的
/// <c>BeforeInitialization</c> / <c>AfterInitialization</c>，因为「之前/之后」相对的是
/// 初始化回调（<c>[PostConstruct]</c> 与 <c>InitMethod</c>），而不是构造。
/// </para>
/// </remarks>
public interface IBeanPostProcessor
{
    /// <summary>
    /// 在初始化回调之前处理实例。返回 <see langword="null"/> 表示不替换。
    /// </summary>
    /// <param name="instance">已完成注入的实例。</param>
    /// <param name="serviceKey">正在创建的 Bean 对应的服务键。</param>
    /// <returns>替换后的实例；不需要替换时返回 <paramref name="instance"/> 或 <see langword="null"/>。</returns>
    object? BeforeInitialization(object instance, ServiceKey serviceKey);

    /// <summary>
    /// 在初始化回调之后处理实例。返回 <see langword="null"/> 表示不替换。
    /// </summary>
    /// <param name="instance">已执行完初始化回调的实例。</param>
    /// <param name="serviceKey">正在创建的 Bean 对应的服务键。</param>
    /// <returns>替换后的实例；不需要替换时返回 <paramref name="instance"/> 或 <see langword="null"/>。</returns>
    object? AfterInitialization(object instance, ServiceKey serviceKey);
}

/// <summary>
/// 可排序的启动钩子：容器构建完成后按 <see cref="Index"/> 升序执行。
/// </summary>
/// <remarks>
/// 与 <see cref="IBeanPostProcessor"/> 的分工：后置处理器作用于「每个 Bean」，
/// 本接口作用于「整个应用一次」。典型用途是预热缓存、校验配置、启动后台任务。
/// </remarks>
public interface IOrderedStartable
{
    /// <summary>执行顺序，值小者先执行。</summary>
    int Index { get; }

    /// <summary>执行启动逻辑。</summary>
    void Start();
}
