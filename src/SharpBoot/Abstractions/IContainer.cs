namespace SharpBoot.Abstractions;

/// <summary>
/// 与容器无关的服务解析入口。
/// </summary>
/// <remarks>
/// 实现由后端提供。应用代码应只依赖本接口，避免直接依赖某个容器厂商的 API。
/// </remarks>
public interface IContainer : IDisposable, IAsyncDisposable
{
    /// <summary>按服务键解析实例。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>解析到的实例。</returns>
    /// <exception cref="InvalidOperationException">服务未注册或创建失败。</exception>
    object Resolve(ServiceKey key);

    /// <summary>按服务键解析实例，找不到时返回 <see langword="null"/>。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>实例，或 <see langword="null"/>。</returns>
    object? ResolveOptional(ServiceKey key);

    /// <summary>
    /// 只按名称解析实例，不限定服务类型。
    /// </summary>
    /// <param name="name">Bean 名称。</param>
    /// <returns>实例；没有该名称的注册时返回 <see langword="null"/>。</returns>
    /// <remarks>
    /// 供表达式里的 <c>@beanName</c> 使用：调用方只知道名字，不知道类型。
    /// 同一名称被多个类型注册时返回第一个匹配，由后端保证顺序稳定。
    /// </remarks>
    object? ResolveOptionalByName(string name);

    /// <summary>解析指定服务类型的全部注册，顺序由后端保证稳定。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>实例列表；没有注册时为空列表。</returns>
    IReadOnlyList<object> ResolveAll(Type serviceType);

    /// <summary>
    /// 按「Bean 名称 → 实例」解析指定服务类型的全部**具名**注册。
    /// </summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>名称到实例的映射；没有具名注册时为空字典。</returns>
    /// <remarks>
    /// <para>
    /// 对应 Spring 的 <c>Map&lt;String, T&gt;</c> 注入。键是 Bean 名：<c>[Service("alipay")]</c> 用
    /// <c>alipay</c>，未显式命名时用引擎推导的名称（类型名首字母小写）。
    /// </para>
    /// <para>
    /// 只包含**具名**注册：无名键（按类型解析用）与 <c>[Primary]</c> 的专用键都不会出现在结果里。
    /// 同一实现同时有无名键与名称键时，这里返回的是名称键对应的那一份——与集合解析（只收无名键）
    /// 恰好互补，两者都能拿到，但语义不同。
    /// </para>
    /// </remarks>
    IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType);

    /// <summary>判断服务是否已注册。</summary>
    /// <param name="key">服务键。</param>
    /// <returns>已注册返回 <see langword="true"/>。</returns>
    bool IsRegistered(ServiceKey key);

    /// <summary>
    /// 统计指定服务类型的注册数量，用于检测「多候选歧义」与 <c>[Primary]</c> 选择。
    /// </summary>
    /// <param name="serviceType">服务类型。</param>
    /// <returns>注册条数。</returns>
    /// <remarks>只统计无名键的注册，与后端注册表的统计口径一致。</remarks>
    int CountRegistrations(Type serviceType);

    /// <summary>创建一个子作用域，用于 <see cref="BeanLifetime.Scoped"/> 注册。</summary>
    /// <returns>新的作用域。</returns>
    IServiceScope CreateScope();
}
