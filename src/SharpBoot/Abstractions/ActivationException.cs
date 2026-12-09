namespace SharpBoot.Abstractions;

/// <summary>
/// 激活相关错误的基类。
/// </summary>
public class ActivationException : Exception
{
    /// <summary>创建实例。</summary>
    public ActivationException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public ActivationException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public ActivationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 循环依赖错误。构造器循环依赖不支持，只能通过 <c>[Lazy]</c> 或改为属性注入解决。
/// </summary>
public sealed class CircularDependencyException : ActivationException
{
    /// <summary>创建实例。</summary>
    public CircularDependencyException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public CircularDependencyException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public CircularDependencyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="chain">依赖链路，用于拼进消息。</param>
    public CircularDependencyException(IEnumerable<string> chain)
        : base("检测到循环依赖：" + string.Join(" -> ", chain)
            + "。构造器循环依赖不支持，请改用 [Lazy] 或属性注入。")
    {
        Chain = [.. chain];
    }

    /// <summary>依赖链路。</summary>
    public IReadOnlyList<string> Chain { get; } = [];
}

/// <summary>
/// 注入失败：找不到服务、成员不可写、参数无法转换等。
/// </summary>
public sealed class InjectionException : ActivationException
{
    /// <summary>创建实例。</summary>
    public InjectionException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public InjectionException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public InjectionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
