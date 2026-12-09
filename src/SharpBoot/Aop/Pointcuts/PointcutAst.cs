namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 切入点语法树节点。
/// </summary>
public abstract record PointcutNode
{
    /// <summary>在原始表达式中的起始下标。</summary>
    public required int Position { get; init; }
}

/// <summary>逻辑与。</summary>
public sealed record AndNode : PointcutNode
{
    /// <summary>左操作数。</summary>
    public required PointcutNode Left { get; init; }

    /// <summary>右操作数。</summary>
    public required PointcutNode Right { get; init; }
}

/// <summary>逻辑或。</summary>
public sealed record OrNode : PointcutNode
{
    /// <summary>左操作数。</summary>
    public required PointcutNode Left { get; init; }

    /// <summary>右操作数。</summary>
    public required PointcutNode Right { get; init; }
}

/// <summary>逻辑非。</summary>
public sealed record NotNode : PointcutNode
{
    /// <summary>操作数。</summary>
    public required PointcutNode Operand { get; init; }
}

/// <summary>
/// 匹配模式的通用形状：类型模式 / 方法模式 / 名称模式。
/// </summary>
/// <remarks>
/// 通配由 <see cref="Segments"/> 表达：每段可能是字面、<c>*</c> 或 <c>..</c>。
/// 统一的形状让 matcher 只需要一套匹配逻辑。
/// </remarks>
public sealed class PatternSegments
{
    /// <summary>段列表。</summary>
    public required IReadOnlyList<string> Segments { get; init; }

    /// <summary>原始文本，用于诊断。</summary>
    public required string Text { get; init; }

    /// <summary>返回便于诊断的文本。</summary>
    /// <returns>原始模式。</returns>
    public override string ToString() => Text;
}

/// <summary>
/// <c>execution([修饰符] 返回类型 [声明类型.]方法名(参数) [throws ...])</c>。
/// </summary>
public sealed record ExecutionNode : PointcutNode
{
    /// <summary>返回类型模式；<c>*</c> 表示任意。</summary>
    public required PatternSegments ReturnType { get; init; }

    /// <summary>声明类型模式；为空表示不限定。</summary>
    public PatternSegments? DeclaringType { get; init; }

    /// <summary>方法名模式。</summary>
    public required PatternSegments MethodName { get; init; }

    /// <summary>参数类型模式；<c>..</c> 表示任意参数序列。</summary>
    public required IReadOnlyList<PatternSegments> Parameters { get; init; }

    /// <summary>参数部分是否以 <c>..</c> 开头（允许任意前缀参数）。</summary>
    public bool ParametersStartWithWildcard { get; init; }

    /// <summary>参数部分是否以 <c>..</c> 结尾（允许任意后缀参数）。</summary>
    public bool ParametersEndWithWildcard { get; init; }

    /// <summary>参数列表是否整体为 <c>(..)</c>，即接受任意参数。</summary>
    public bool AnyParameters { get; init; }
}

/// <summary>
/// <c>within(类型模式)</c>：限定目标类型。
/// </summary>
public sealed record WithinNode : PointcutNode
{
    /// <summary>类型模式。</summary>
    public required PatternSegments Type { get; init; }
}

/// <summary>
/// <c>@annotation(特性类型)</c>：方法上标注了该特性。
/// </summary>
public sealed record AnnotationNode : PointcutNode
{
    /// <summary>特性类型模式。</summary>
    public required PatternSegments AttributeType { get; init; }
}

/// <summary>
/// <c>@within(特性类型)</c>：声明类型上标注了该特性。
/// </summary>
public sealed record WithinAnnotationNode : PointcutNode
{
    /// <summary>特性类型模式。</summary>
    public required PatternSegments AttributeType { get; init; }
}

/// <summary>
/// <c>@target(特性类型)</c>：运行时目标对象类型上标注了该特性。
/// </summary>
/// <remarks>
/// 与 <c>@within</c> 的区别在继承语义：<c>@target</c> 检查整个继承链，
/// <c>@within</c> 只看声明类型本身。
/// </remarks>
public sealed record TargetAnnotationNode : PointcutNode
{
    /// <summary>特性类型模式。</summary>
    public required PatternSegments AttributeType { get; init; }
}

/// <summary>
/// <c>args(类型, ...)</c>：方法参数类型匹配。
/// </summary>
public sealed record ArgsNode : PointcutNode
{
    /// <summary>参数类型模式。</summary>
    public required IReadOnlyList<PatternSegments> Parameters { get; init; }

    /// <summary>是否以 <c>..</c> 结尾，允许任意后缀参数。</summary>
    public bool EndsWithWildcard { get; init; }
}

/// <summary>
/// <c>bean(名称模式)</c>：按 Bean 名称限定。
/// </summary>
public sealed record BeanNode : PointcutNode
{
    /// <summary>名称模式，可含 <c>*</c>。</summary>
    public required PatternSegments Name { get; init; }
}

/// <summary>
/// <c>true()</c>：恒为真，用于占位。
/// </summary>
public sealed record TrueNode : PointcutNode
{
}
