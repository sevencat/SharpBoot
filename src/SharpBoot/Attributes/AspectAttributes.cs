namespace SharpBoot.Attributes;

/// <summary>
/// 标记一个类为切面。切面本身也是容器组件，可通过构造器与属性注入依赖。
/// </summary>
/// <remarks>
/// 只支持接口代理（BCL <c>DispatchProxy</c>），不支持类代理。
/// 因此切面只能作用于通过接口解析的调用；目标类型没有接口时该切面不生效并产生诊断。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class AspectAttribute : Attribute
{
    /// <summary>通知链顺序，值小者在外层。</summary>
    public int Order { get; set; }

    /// <summary>分组名，用于把同一组的多个通知合并为一个链节点。</summary>
    public string? GroupName { get; set; }
}

/// <summary>
/// 声明切入点表达式（AspectJ 子集）。
/// </summary>
/// <remarks>
/// 支持的指示符：<c>execution</c>、<c>within</c>、<c>@annotation</c>、<c>@within</c>、
/// <c>@target</c>、<c>args</c>、<c>bean</c>，可用 <c>&amp;&amp;</c>、<c>||</c>、<c>!</c> 与括号组合，
/// 通配符为 <c>*</c>、<c>..</c>、<c>+</c>。详见 docs/decisions.md §7.4。
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class PointcutAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="expression">切入点表达式。</param>
    public PointcutAttribute(string expression)
    {
        Expression = expression;
    }

    /// <summary>切入点表达式。</summary>
    public string Expression { get; }

    /// <summary>通知链顺序，值小者在外层。</summary>
    public int Order { get; set; }

    /// <summary>分组名，需与通知方法上的分组名一致。</summary>
    public string? GroupName { get; set; }
}

/// <summary>
/// 通知方法基类：声明顺序与分组。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public abstract class AdviceAttribute : Attribute
{
    /// <summary>通知顺序，值小者在外层。</summary>
    public int Order { get; set; }

    /// <summary>分组名，与 <see cref="PointcutAttribute.GroupName"/> 对应。</summary>
    public string? GroupName { get; set; }
}

/// <summary>
/// 前置通知：目标方法执行前调用。签名通常为 <c>void Before()</c> 或带可注入参数。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class BeforeAttribute : AdviceAttribute
{
}

/// <summary>
/// 环绕通知：包裹目标方法。方法须接收 <see cref="Abstractions.IAspectInvocation"/> 并可调用其 <c>ProceedAsync</c>。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AroundAttribute : AdviceAttribute
{
}

/// <summary>
/// 后置通知：无论成功或异常都执行，语义等同 <c>finally</c>。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AfterAttribute : AdviceAttribute
{
}

/// <summary>
/// 返回通知：目标方法正常返回后执行，异常时不执行。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AfterReturningAttribute : AdviceAttribute
{
}

/// <summary>
/// 异常通知：目标方法抛异常后执行。可用 <see cref="ExceptionType"/> 限定异常类型。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AfterThrowingAttribute : AdviceAttribute
{
    /// <summary>只在该异常类型（含子类）下触发；为 <see langword="null"/> 时匹配任意异常。</summary>
    public Type? ExceptionType { get; set; }
}

/// <summary>
/// 排除切面：标记在本类或方法上时不生成代理。
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Interface,
    AllowMultiple = true,
    Inherited = true)]
public sealed class IgnoreAopAttribute : Attribute
{
    /// <summary>要排除的切面或通知类型；为空表示排除全部。</summary>
    public Type[]? Targets { get; set; }
}
