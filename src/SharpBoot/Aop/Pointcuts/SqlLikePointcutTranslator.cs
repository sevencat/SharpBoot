using System.Text;

namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 把 Autofac.Annotation 的 SQL-Like 属性写法翻译成切入点表达式。
/// </summary>
/// <remarks>
/// <para>
/// 老库的切入点用属性声明：<c>[Pointcut(Class = "*Service", Method = "Get*", RetType = "*")]</c>。
/// 本类把它翻译成等价的 AspectJ 表达式，便于迁移时只改注解不改语义。
/// </para>
/// <para>
/// 映射关系：
/// </para>
/// <list type="bullet">
/// <item><c>NameSpace</c> → <c>within(ns.Class)</c> 的类型部分</item>
/// <item><c>Class</c> → 声明类型模式（<c>*</c>/<c>?</c> 转成 <c>*</c>）</item>
/// <item><c>RetType</c> → 返回类型模式</item>
/// <item><c>Method</c> → 方法名模式</item>
/// <item><c>AttributeType</c> → 追加 <c>@annotation(attr)</c></item>
/// </list>
/// </remarks>
public static class SqlLikePointcutTranslator
{
    /// <summary>
    /// 生成等价表达式。
    /// </summary>
    /// <param name="nameSpace">命名空间模式；为空表示不限定。</param>
    /// <param name="className">类名模式；为空表示不限定。</param>
    /// <param name="methodName">方法名模式；为空表示不限定。</param>
    /// <param name="returnType">返回类型模式；为空表示不限定。</param>
    /// <param name="attributeType">注解类型模式；为空表示不限定。</param>
    /// <returns>切入点表达式。</returns>
    public static string Translate(
        string? nameSpace = null,
        string? className = null,
        string? methodName = null,
        string? returnType = null,
        string? attributeType = null)
    {
        var parts = new List<string>();

        // 全部参数为空时退化为恒真：老库的「[Pointcut] 全空」等价于匹配所有方法，
        // 而不是生成一个空条件的 execution(*(..))——后者语义不同且容易误伤。
        var typePattern = CombineType(nameSpace, className);
        var hasAnyCondition = typePattern is not null
            || !string.IsNullOrWhiteSpace(methodName)
            || !string.IsNullOrWhiteSpace(returnType)
            || !string.IsNullOrWhiteSpace(attributeType);

        if (!hasAnyCondition)
        {
            return "true()";
        }

        var execution = new StringBuilder("execution(");

        execution.Append(Normalize(returnType) ?? "*").Append(' ');

        if (typePattern is not null)
        {
            execution.Append(typePattern).Append('.');
        }

        execution.Append(Normalize(methodName) ?? "*").Append("(..))");
        parts.Add(execution.ToString());

        if (!string.IsNullOrWhiteSpace(attributeType))
        {
            parts.Add($"@annotation({Normalize(attributeType)})");
        }

        return string.Join(" && ", parts);
    }

    private static string? CombineType(string? nameSpace, string? className)
    {
        var normalizedNs = Normalize(nameSpace);
        var normalizedClass = Normalize(className);

        if (normalizedNs is null)
        {
            return normalizedClass;
        }

        return normalizedClass is null
            ? normalizedNs + ".*"
            : $"{normalizedNs}.{normalizedClass}";
    }

    /// <summary>
    /// 把 SQL-Like 的 <c>%</c>/<c>_</c> 与通配的 <c>?</c> 归一为切入点语法。
    /// </summary>
    /// <param name="pattern">原始模式。</param>
    /// <returns>归一后的模式；空输入返回 <see langword="null"/>。</returns>
    private static string? Normalize(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        var trimmed = pattern.Trim();

        // 切入点语法只支持 `*`，因此把 SQL 的 `%` 与单字符的 `_`/`?` 都收敛成 `*`。
        // 这是有意的近似：老库的单字符通配极少用，统一成 `*` 比引入第二种通配更省心。
        return trimmed
            .Replace("%", "*", StringComparison.Ordinal)
            .Replace("_", "*", StringComparison.Ordinal)
            .Replace("?", "*", StringComparison.Ordinal);
    }
}
