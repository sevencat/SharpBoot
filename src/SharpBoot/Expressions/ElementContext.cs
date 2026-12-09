using SharpBoot.Abstractions;

namespace SharpBoot.Expressions;

/// <summary>
/// 元素作用域的上下文：让集合运算里的 <c>#this</c> 指向当前元素。
/// </summary>
/// <remarks>
/// <para>
/// 只覆盖 <see cref="Root"/>（对应 <c>#this</c> 与 <c>#root</c>）与变量的读取优先级，
/// 其余能力（容器、变量写入）全部转交外层：在投影表达式里给变量赋值应当对外层可见，
/// 否则 <c>(a.!{#sum = #sum + 1})</c> 这类累加写法会静默失效。
/// </para>
/// <para>
/// <c>#root</c> 在元素作用域里也指向元素而不是最初的根对象——这与 SpEL 一致，
/// 因为选择/投影内部的表达式本身就以元素为根。
/// </para>
/// </remarks>
internal sealed class ElementContext : IExpressionContext
{
    private readonly IExpressionContext _parent;

    internal ElementContext(IExpressionContext parent, object? element)
    {
        _parent = parent;
        Root = element;
    }

    /// <inheritdoc />
    public IContainer? Container => _parent.Container;

    /// <inheritdoc />
    public object? Root { get; }

    /// <inheritdoc />
    public IDictionary<string, object?> Variables => _parent.Variables;
}
