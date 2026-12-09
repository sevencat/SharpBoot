namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 切入点表达式错误。
/// </summary>
public class PointcutException : Exception
{
    /// <summary>创建实例。</summary>
    public PointcutException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public PointcutException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public PointcutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 切入点表达式的语法错误，带出错位置。
/// </summary>
public sealed class PointcutSyntaxException : PointcutException
{
    /// <summary>创建实例。</summary>
    public PointcutSyntaxException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public PointcutSyntaxException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public PointcutSyntaxException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="expression">完整表达式。</param>
    /// <param name="position">出错位置（从 0 开始的字符下标）。</param>
    /// <param name="message">错误说明。</param>
    public PointcutSyntaxException(string expression, int position, string message)
        : base($"切入点表达式第 {position} 个字符处出错：{message}。表达式：{expression}")
    {
        Expression = expression;
        Position = position;
    }

    /// <summary>完整表达式文本。</summary>
    public string? Expression { get; }

    /// <summary>出错位置；未知时为 -1。</summary>
    public int Position { get; } = -1;
}
