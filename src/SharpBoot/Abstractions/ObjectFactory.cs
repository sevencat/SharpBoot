namespace SharpBoot.Abstractions;

/// <summary>
/// 延迟获取服务实例的工厂，语义对齐 Spring 的 <c>ObjectProvider</c>。
/// </summary>
/// <typeparam name="T">服务类型。</typeparam>
/// <remarks>
/// 与注入 <c>T</c> 不同，注入本类型不会立即创建实例，适合用来打破
/// 「创建成本高」或「可能与当前对象形成依赖环」的场景。
/// </remarks>
public abstract class ObjectFactory<T>
{
    /// <summary>获取实例；不可解析时抛出异常。</summary>
    /// <returns>实例。</returns>
    public abstract T GetObject();

    /// <summary>尝试获取实例。</summary>
    /// <param name="value">实例；不可解析时为默认值。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    public virtual bool TryGetObject(out T? value)
    {
        try
        {
            value = GetObject();
            return value is not null;
        }
        catch (Exception)
        {
            value = default;
            return false;
        }
    }
}
