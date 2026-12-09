namespace SharpBoot.Expressions;

/// <summary>
/// 表达式相关错误的基类。
/// </summary>
public class ExpressionException : Exception
{
    /// <summary>创建实例。</summary>
    public ExpressionException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public ExpressionException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public ExpressionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 表达式语法错误。消息中包含出错位置，便于定位 <c>@Value</c> 里的表达式。
/// </summary>
public class ExpressionSyntaxException : ExpressionException
{
    /// <summary>创建实例。</summary>
    public ExpressionSyntaxException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息，建议包含行列位置。</param>
    public ExpressionSyntaxException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public ExpressionSyntaxException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="expression">完整表达式文本。</param>
    /// <param name="position">出错位置（从 0 开始的字符下标）。</param>
    /// <param name="message">错误说明。</param>
    public ExpressionSyntaxException(string expression, int position, string message)
        : base($"表达式第 {position} 个字符处出错：{message}。表达式：{expression}")
    {
        Expression = expression;
        Position = position;
    }

    /// <summary>完整表达式文本。</summary>
    public string? Expression { get; }

    /// <summary>出错位置（从 0 开始的字符下标）；未知时为 -1。</summary>
    public int Position { get; } = -1;
}

/// <summary>
/// 表达式求值期错误，例如成员不存在、类型不匹配、被安全策略拒绝。
/// </summary>
public class ExpressionEvaluationException : ExpressionException
{
    /// <summary>创建实例。</summary>
    public ExpressionEvaluationException()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    public ExpressionEvaluationException(string message)
        : base(message)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="message">错误消息。</param>
    /// <param name="innerException">内部异常。</param>
    public ExpressionEvaluationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
