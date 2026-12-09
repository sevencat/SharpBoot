namespace SharpBoot.Abstractions;

/// <summary>
/// 表达式引擎能力位，用于在运行期（尤其是 NativeAOT）报告实际可用的语法范围。
/// </summary>
[Flags]
public enum ExpressionCapabilities
{
    /// <summary>没有任何能力可用。</summary>
    None = 0,

    /// <summary>算术、比较、逻辑与三元运算符。</summary>
    Operators = 1 << 0,

    /// <summary>属性与索引访问。</summary>
    MemberAccess = 1 << 1,

    /// <summary>实例方法调用。</summary>
    MethodCall = 1 << 2,

    /// <summary>类型引用（<c>T(...)</c>）。</summary>
    TypeReference = 1 << 3,

    /// <summary>对象构造（<c>new</c> 与内联集合）。</summary>
    Construction = 1 << 4,

    /// <summary>静态成员访问。</summary>
    StaticAccess = 1 << 5,

    /// <summary>选择与投影。</summary>
    Projection = 1 << 6,

    /// <summary>聚合函数（count/sum/min/max 等）。</summary>
    Aggregation = 1 << 7,

    /// <summary>在 <see cref="Operators"/> 之外还允许成员访问与集合处理的常规组合。</summary>
    Default = Operators | MemberAccess | MethodCall | Construction | Projection | Aggregation,
}

/// <summary>
/// 表达式求值上下文。
/// </summary>
public interface IExpressionContext
{
    /// <summary>容器；允许表达式通过 <c>@beanName</c> 取 Bean。为 <see langword="null"/> 时禁用该能力。</summary>
    IContainer? Container { get; }

    /// <summary>表达式根对象，对应 <c>#root</c>。</summary>
    object? Root { get; }

    /// <summary>
    /// 自定义变量，对应 <c>#name</c>。
    /// </summary>
    /// <remarks>
    /// 刻意用可写字典：表达式支持 <c>#name = value</c> 赋值，
    /// 且求值过程中写入的变量应当被调用方观察到（与 Spring 的变量绑定一致）。
    /// </remarks>
    IDictionary<string, object?> Variables { get; }
}

/// <summary>
/// SpEL 风格表达式引擎契约。实现位于 <c>SharpBoot.Expressions</c>，
/// 上层只依赖本接口，便于替换实现或限制语法范围。
/// </summary>
public interface IExpressionEngine
{
    /// <summary>当前实例实际支持的能力集合。</summary>
    ExpressionCapabilities Capabilities { get; }

    /// <summary>求值表达式。</summary>
    /// <param name="expression">表达式文本，不含 <c>#{}</c> 包裹。</param>
    /// <param name="context">求值上下文。</param>
    /// <returns>求值结果，可能为 <see langword="null"/>。</returns>
    /// <exception cref="SharpBoot.Expressions.ExpressionSyntaxException">表达式语法错误。</exception>
    object? Evaluate(string expression, IExpressionContext context);

    /// <summary>尝试求值表达式，失败时不抛异常。</summary>
    /// <param name="expression">表达式文本。</param>
    /// <param name="context">求值上下文。</param>
    /// <param name="value">求值结果。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    bool TryEvaluate(string expression, IExpressionContext context, out object? value);
}
