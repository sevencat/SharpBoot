using SharpBoot.Abstractions;

namespace SharpBoot.Expressions;

/// <summary>
/// <see cref="IExpressionContext"/> 的默认实现，供直接求值时使用。
/// </summary>
/// <remarks>
/// 传入的变量字典会被<strong>直接使用</strong>而不是复制：
/// 表达式的 <c>#name = value</c> 赋值必须能让调用方看到结果，
/// 复制一份会让赋值变成看似成功、实则无效。
/// </remarks>
public sealed class ExpressionContext : IExpressionContext
{
    /// <summary>创建实例。</summary>
    /// <param name="root">根对象，对应 <c>#root</c> 与 <c>#this</c>。</param>
    /// <param name="container">容器；允许表达式通过 <c>@bean</c> 取 Bean。</param>
    /// <param name="variables">
    /// 变量字典；为 <see langword="null"/> 时新建一个。传入的字典会被直接使用。
    /// </param>
    public ExpressionContext(
        object? root = null,
        IContainer? container = null,
        IDictionary<string, object?>? variables = null)
    {
        Root = root;
        Container = container;
        Variables = variables ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    /// <summary>空上下文：无根对象、无容器、无变量。</summary>
    public static ExpressionContext Empty { get; } = new();

    /// <inheritdoc />
    public IContainer? Container { get; }

    /// <inheritdoc />
    public object? Root { get; }

    /// <inheritdoc />
    public IDictionary<string, object?> Variables { get; }
}
