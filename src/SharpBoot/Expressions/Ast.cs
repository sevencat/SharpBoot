namespace SharpBoot.Expressions;

/// <summary>
/// 表达式语法树节点。
/// </summary>
/// <remarks>
/// 全部为不可变记录：解析一次、多次求值（同一表达式可用不同根对象重复求值）。
/// </remarks>
public abstract record ExpressionNode
{
    /// <summary>在原始表达式中的起始字符下标。</summary>
    public required int Position { get; init; }
}

/// <summary>字面量。</summary>
public sealed record LiteralNode : ExpressionNode
{
    /// <summary>已解析的值。</summary>
    public required object? Value { get; init; }
}

/// <summary>一元运算。</summary>
public sealed record UnaryNode : ExpressionNode
{
    /// <summary>运算符：<c>!</c> 或 <c>-</c>。</summary>
    public required string Operator { get; init; }

    /// <summary>操作数。</summary>
    public required ExpressionNode Operand { get; init; }
}

/// <summary>二元运算。</summary>
public sealed record BinaryNode : ExpressionNode
{
    /// <summary>规范化后的运算符文本。</summary>
    public required string Operator { get; init; }

    /// <summary>左操作数。</summary>
    public required ExpressionNode Left { get; init; }

    /// <summary>右操作数。</summary>
    public required ExpressionNode Right { get; init; }
}

/// <summary>三元运算。</summary>
public sealed record ConditionalNode : ExpressionNode
{
    /// <summary>条件。</summary>
    public required ExpressionNode Condition { get; init; }

    /// <summary>条件为真时的结果。</summary>
    public required ExpressionNode WhenTrue { get; init; }

    /// <summary>条件为假时的结果。</summary>
    public required ExpressionNode WhenFalse { get; init; }
}

/// <summary>变量引用，如 <c>#root</c>。</summary>
public sealed record VariableNode : ExpressionNode
{
    /// <summary>变量名（不含 <c>#</c>）。</summary>
    public required string Name { get; init; }
}

/// <summary>
/// 裸标识符：按属性或字段在根对象上取值。
/// </summary>
public sealed record IdentifierNode : ExpressionNode
{
    /// <summary>标识符。</summary>
    public required string Name { get; init; }
}

/// <summary>给变量赋值。</summary>
/// <remarks>
/// 赋值写回 <see cref="Abstractions.IExpressionContext.Variables"/> 对应的字典；
/// 该字典为只读视图时抛 <see cref="ExpressionEvaluationException"/>。
/// </remarks>
public sealed record AssignNode : ExpressionNode
{
    /// <summary>变量名（不含 <c>#</c>）。</summary>
    public required string Name { get; init; }

    /// <summary>新值。</summary>
    public required ExpressionNode Value { get; init; }
}

/// <summary>表达式列表，按顺序求值并返回最后一个结果。</summary>
public sealed record SequenceNode : ExpressionNode
{
    /// <summary>各表达式。</summary>
    public required IReadOnlyList<ExpressionNode> Items { get; init; }
}

/// <summary>
/// 成员访问：<c>target.Name</c>。
/// </summary>
public sealed record MemberNode : ExpressionNode
{
    /// <summary>被访问的对象表达式。</summary>
    public required ExpressionNode Target { get; init; }

    /// <summary>属性或字段名。</summary>
    public required string Name { get; init; }
}

/// <summary>
/// 索引访问：<c>target[index]</c>。
/// </summary>
public sealed record IndexNode : ExpressionNode
{
    /// <summary>被索引的对象表达式。</summary>
    public required ExpressionNode Target { get; init; }

    /// <summary>索引表达式。</summary>
    public required ExpressionNode Index { get; init; }
}

/// <summary>
/// 方法调用：<c>target.Method(args)</c>、静态调用 <c>Type.Method(args)</c>，
/// 或裸调用 <c>Method(args)</c>（在根对象上调用）。
/// </summary>
public sealed record CallNode : ExpressionNode
{
    /// <summary>
    /// 接收者；为 <see langword="null"/> 且 <see cref="StaticType"/> 也为 <see langword="null"/> 时，
    /// 表示在根对象上调用。
    /// </summary>
    public ExpressionNode? Target { get; init; }

    /// <summary>
    /// 静态调用的类型节点（来自 <c>T(...)</c> 或类型名解析）；为 <see langword="null"/> 表示为实例调用。
    /// </summary>
    public TypeNode? StaticType { get; init; }

    /// <summary>方法名。</summary>
    public required string MethodName { get; init; }

    /// <summary>参数表达式。</summary>
    public required IReadOnlyList<ExpressionNode> Arguments { get; init; }
}

/// <summary>
/// 类型引用：<c>T(Namespace.Type, Assembly)</c>，或由标识符解析出的类型名。
/// </summary>
public sealed record TypeNode : ExpressionNode
{
    /// <summary>类型名，可含命名空间限定。</summary>
    public required string TypeName { get; init; }

    /// <summary>可选程序集名。</summary>
    public string? AssemblyName { get; init; }
}

/// <summary>
/// 对象构造：<c>new Namespace.Type(args)</c>；<c>args</c> 为空时等价于无参构造。
/// </summary>
public sealed record NewNode : ExpressionNode
{
    /// <summary>要构造的类型。</summary>
    public required TypeNode Type { get; init; }

    /// <summary>构造参数。</summary>
    public required IReadOnlyList<ExpressionNode> Arguments { get; init; }
}

/// <summary>
/// 内联列表：<c>{1, 2, 3}</c>。
/// </summary>
public sealed record ListNode : ExpressionNode
{
    /// <summary>元素表达式。</summary>
    public required IReadOnlyList<ExpressionNode> Items { get; init; }
}

/// <summary>
/// 内联字典：<c>#{'a': 1}</c>。
/// </summary>
public sealed record MapNode : ExpressionNode
{
    /// <summary>键表达式。</summary>
    public required IReadOnlyList<ExpressionNode> Keys { get; init; }

    /// <summary>值表达式，与 <see cref="Keys"/> 一一对应。</summary>
    public required IReadOnlyList<ExpressionNode> Values { get; init; }
}

/// <summary>
/// 集合运算的种类。
/// </summary>
public enum CollectionOperator
{
    /// <summary>筛选：<c>.?{cond}</c>，返回满足条件的元素集合。</summary>
    Select = 0,

    /// <summary>投影：<c>.!{expr}</c>，对每个元素求值后收集结果。</summary>
    Project = 1,

    /// <summary>第一个匹配：<c>.^{cond}</c>。</summary>
    First = 2,

    /// <summary>最后一个匹配：<c>.${cond}</c>。</summary>
    Last = 3,
}

/// <summary>
/// 集合筛选或投影：<c>target.?{cond}</c>、<c>target.!{expr}</c>、<c>.^{cond}</c>、<c>.${cond}</c>。
/// </summary>
/// <remarks>
/// 条件里的 <c>#this</c> 指向当前元素。投影里同样可用 <c>#this</c>。
/// </remarks>
public sealed record CollectionNode : ExpressionNode
{
    /// <summary>被操作的集合表达式。</summary>
    public required ExpressionNode Target { get; init; }

    /// <summary>运算种类。</summary>
    public CollectionOperator Operator { get; init; }

    /// <summary>条件或投影表达式。</summary>
    public required ExpressionNode Body { get; init; }
}

/// <summary>
/// 容器 Bean 引用：<c>@beanName</c> 或 <c>@(TypeName)</c>。
/// </summary>
public sealed record BeanNode : ExpressionNode
{
    /// <summary>Bean 名或类型名。</summary>
    public required string Reference { get; init; }

    /// <summary>是否为类型引用（<c>@(Type)</c> 语法）。</summary>
    public bool IsTypeReference { get; init; }
}

/// <summary>
/// 集合聚合函数：<c>.count()</c>、<c>.sum()</c>、<c>.average()</c>、<c>.min()</c>、
/// <c>.max()</c>、<c>.nonNull()</c>、<c>.distinct()</c>、<c>.sort()</c>。
/// </summary>
public sealed record AggregationNode : ExpressionNode
{
    /// <summary>被操作的集合表达式。</summary>
    public required ExpressionNode Target { get; init; }

    /// <summary>函数名（小写）。</summary>
    public required string Function { get; init; }

    /// <summary>可选参数，例如 <c>distinct(true)</c> 的 <c>true</c>。</summary>
    public IReadOnlyList<ExpressionNode> Arguments { get; init; } = [];
}
