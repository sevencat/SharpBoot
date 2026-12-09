using SharpBoot.Abstractions;

namespace SharpBoot.Attributes;

/// <summary>
/// 条件求值上下文，由引擎在注册期提供。
/// </summary>
public interface IConditionContext
{
    /// <summary>当前已登记的注册，用于 <c>OnBean</c> 系列判断。</summary>
    IBeanRegistry Registry { get; }

    /// <summary>当前的配置视图。</summary>
    IConfigurationView Configuration { get; }

    /// <summary>已激活的 profile 名称。</summary>
    IReadOnlyCollection<string> ActiveProfiles { get; }

    /// <summary>按完整类型名查找类型，找不到返回 <see langword="null"/>。</summary>
    /// <param name="fullName">类型全名，例如 <c>MyLib.Optional.Feature</c>。</param>
    /// <returns>找到的类型，或 <see langword="null"/>。</returns>
    Type? FindType(string fullName);

    /// <summary>对表达式求值并转为布尔；求值失败视为 <see langword="false"/>。</summary>
    /// <param name="expression">表达式文本。</param>
    /// <returns>布尔结果。</returns>
    bool EvaluateExpression(string expression);
}

/// <summary>
/// 条件装配基类。派生注解实现 <see cref="Matches"/>，返回 <see langword="false"/> 时对应注册被跳过。
/// </summary>
/// <remarks>
/// 条件在注册阶段按稳定顺序即时求值，因此 <c>OnBean</c>/<c>OnMissingBean</c> 的结果
/// 只反映「求值时刻之前」的注册。需要后向依赖时应调整 <c>[Order]</c>。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public abstract class ConditionalAttribute : Attribute
{
    /// <summary>判断条件是否满足。</summary>
    /// <param name="context">条件求值上下文。</param>
    /// <returns>满足返回 <see langword="true"/>，即保留该注册。</returns>
    public abstract bool Matches(IConditionContext context);
}

/// <summary>
/// 容器中已存在指定 Bean 之一时成立。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnBeanAttribute : ConditionalAttribute
{
    /// <summary>按类型判断。</summary>
    public Type[] Types { get; set; } = [];

    /// <summary>按名称判断。</summary>
    public string[] Names { get; set; } = [];

    /// <summary>按类型与名称共同判断。</summary>
    public ServiceKey[] Keys { get; set; } = [];

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var key in Keys)
        {
            if (context.Registry.IsRegistered(key))
            {
                return true;
            }
        }

        foreach (var type in Types)
        {
            if (context.Registry.IsRegistered(ServiceKey.Of(type)))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// 容器中不存在任何指定 Bean 时成立。常用于提供默认实现。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnMissingBeanAttribute : ConditionalAttribute
{
    /// <summary>按类型判断。</summary>
    public Type[] Types { get; set; } = [];

    /// <summary>按名称判断。</summary>
    public string[] Names { get; set; } = [];

    /// <summary>按类型与名称共同判断。</summary>
    public ServiceKey[] Keys { get; set; } = [];

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var key in Keys)
        {
            if (context.Registry.IsRegistered(key))
            {
                return false;
            }
        }

        foreach (var type in Types)
        {
            if (context.Registry.IsRegistered(ServiceKey.Of(type)))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// 指定类型存在且只有一个候选（或存在主候选）时成立。
/// </summary>
/// <remarks>
/// 语义对齐 Spring：注册数大于 1 时，只有存在 <c>[Primary]</c> 候选才成立。
/// 不同之处是这里的 <see cref="ConditionalOnSingleCandidateAttribute"/> 只按类型统计，
/// 不区分名称。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnSingleCandidateAttribute : ConditionalAttribute
{
    /// <summary>创建实例。</summary>
    /// <param name="type">要检查的服务类型。</param>
    public ConditionalOnSingleCandidateAttribute(Type type)
    {
        Type = type;
    }

    /// <summary>要检查的服务类型。</summary>
    public Type Type { get; }

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Registry.CountRegistrations(Type) == 1;
    }
}

/// <summary>
/// 指定类型可被加载时成立。用于「装有某个可选依赖就自动启用」的自动配置。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnClassAttribute : ConditionalAttribute
{
    /// <summary>类型全名集合，全部可加载时成立。</summary>
    public string[] TypeNames { get; set; } = [];

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var name in TypeNames)
        {
            if (context.FindType(name) is null)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// 指定类型都不可加载时成立。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnMissingClassAttribute : ConditionalAttribute
{
    /// <summary>类型全名集合，全部不可加载时成立。</summary>
    public string[] TypeNames { get; set; } = [];

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var name in TypeNames)
        {
            if (context.FindType(name) is not null)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// 按配置项判断。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnPropertyAttribute : ConditionalAttribute
{
    /// <summary>创建实例。</summary>
    /// <param name="name">配置键。</param>
    public ConditionalOnPropertyAttribute(string name)
    {
        Name = name;
    }

    /// <summary>配置键。</summary>
    public string Name { get; }

    /// <summary>期望值。为 <see langword="null"/> 时只要求键存在。</summary>
    public string? HavingValue { get; set; }

    /// <summary>键不存在时是否视为满足，默认 <see langword="false"/>。</summary>
    public bool MatchIfMissing { get; set; }

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var actual = context.Configuration.GetValue(Name);

        if (actual is null)
        {
            // 只有子节点的分组节点也算「存在」，此时按「无值」处理。
            return context.Configuration.GetChildKeys(Name).Count > 0
                ? HavingValue is null
                : MatchIfMissing;
        }

        if (HavingValue is null)
        {
            return true;
        }

        return string.Equals(actual, HavingValue, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// 表达式结果为真时成立。
/// </summary>
/// <remarks>
/// 求值失败（语法错误、被安全策略拒绝）视为 <see langword="false"/>，并应产生一条诊断。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ConditionalOnExpressionAttribute : ConditionalAttribute
{
    /// <summary>创建实例。</summary>
    /// <param name="expression">表达式文本。</param>
    public ConditionalOnExpressionAttribute(string expression)
    {
        Expression = expression;
    }

    /// <summary>表达式文本。</summary>
    public string Expression { get; }

    /// <inheritdoc />
    public override bool Matches(IConditionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.EvaluateExpression(Expression);
    }
}
