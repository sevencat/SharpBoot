using System.Reflection;
using System.Text.RegularExpressions;

namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 被匹配的目标：实现方法 + 声明类型 + Bean 名称。
/// </summary>
/// <param name="Method">实现方法（不是接口方法）。</param>
/// <param name="DeclaringType">声明该方法的类型。</param>
/// <param name="RuntimeType">运行时实例类型，可能与声明类型不同（继承）。</param>
/// <param name="BeanName">Bean 名称；未知时为 <see langword="null"/>。</param>
public sealed record PointcutTarget(
    MethodInfo Method,
    Type DeclaringType,
    Type RuntimeType,
    string? BeanName = null);

/// <summary>
/// 切入点匹配器：把语法树作用到具体方法上。
/// </summary>
/// <remarks>
/// <para>
/// 匹配只在启动期做一次（每个类型 × 每个方法），因此实现优先正确与可读，
/// 不做正则预编译之外的额外优化。通配匹配用 <see cref="Regex"/> 并有缓存，
/// 因为同一模式会被反复用于成千上万个方法。
/// </para>
/// <para>
/// <c>+</c> 子类型标记通过「模式段以 <c>+</c> 结尾」识别：匹配时先剥掉 <c>+</c>，
/// 再判断目标类型是否可从该类型赋值。
/// </para>
/// </remarks>
public sealed class PointcutMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private readonly PointcutNode _root;

    /// <summary>创建实例。</summary>
    /// <param name="root">已解析的语法树。</param>
    public PointcutMatcher(PointcutNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
    }

    /// <summary>从表达式创建匹配器。</summary>
    /// <param name="expression">切入点表达式。</param>
    /// <returns>匹配器。</returns>
    public static PointcutMatcher Create(string expression)
        => new(PointcutParser.Parse(expression));

    /// <summary>判断目标是否匹配。</summary>
    /// <param name="target">目标。</param>
    /// <returns>匹配返回 <see langword="true"/>。</returns>
    public bool Matches(PointcutTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Matches(_root, target);
    }

    private bool Matches(PointcutNode node, PointcutTarget target) => node switch
    {
        AndNode and => Matches(and.Left, target) && Matches(and.Right, target),
        OrNode or => Matches(or.Left, target) || Matches(or.Right, target),
        NotNode not => !Matches(not.Operand, target),
        TrueNode => true,
        ExecutionNode execution => MatchesExecution(execution, target),
        WithinNode within => MatchesTypePattern(within.Type, target.DeclaringType),
        ArgsNode args => MatchesArgs(args, target),
        BeanNode bean => target.BeanName is not null && MatchesNamePattern(bean.Name, target.BeanName),
        AnnotationNode annotation => HasAnnotation(target.Method, annotation.AttributeType),
        WithinAnnotationNode within => HasAnnotation(target.DeclaringType, within.AttributeType),
        TargetAnnotationNode targetAnnotation => HasAnnotation(target.RuntimeType, targetAnnotation.AttributeType),
        _ => throw new PointcutException($"不支持的语法节点：{node.GetType().Name}"),
    };

    private bool MatchesExecution(ExecutionNode node, PointcutTarget target)
    {
        if (node.DeclaringType is not null
            && !MatchesTypePattern(node.DeclaringType, target.DeclaringType))
        {
            return false;
        }

        if (!MatchesNamePattern(node.MethodName, target.Method.Name))
        {
            return false;
        }

        if (!MatchesNamePattern(node.ReturnType, target.Method.ReturnType.Name))
        {
            return false;
        }

        return MatchesParameterTypes(node, target.Method);
    }

    private bool MatchesParameterTypes(ExecutionNode node, MethodInfo method)
    {
        if (node.AnyParameters)
        {
            return true;
        }

        var actual = method.GetParameters();

        if (node.Parameters.Count > actual.Length)
        {
            return false;
        }

        if (!node.ParametersStartWithWildcard)
        {
            // 前缀逐个比对。
            for (var i = 0; i < node.Parameters.Count; i++)
            {
                if (!MatchesNamePattern(node.Parameters[i], actual[i].ParameterType.Name))
                {
                    return false;
                }
            }

            if (!node.ParametersEndWithWildcard && node.Parameters.Count != actual.Length)
            {
                return false;
            }

            return true;
        }

        // 以 .. 开头：模式参数对齐到末尾。
        var offset = actual.Length - node.Parameters.Count;
        if (offset < 0)
        {
            return false;
        }

        for (var i = 0; i < node.Parameters.Count; i++)
        {
            if (!MatchesNamePattern(node.Parameters[i], actual[offset + i].ParameterType.Name))
            {
                return false;
            }
        }

        return true;
    }

    private bool MatchesArgs(ArgsNode node, PointcutTarget target)
    {
        var actual = target.Method.GetParameters();

        if (node.Parameters.Count > actual.Length)
        {
            return false;
        }

        for (var i = 0; i < node.Parameters.Count; i++)
        {
            if (!MatchesNamePattern(node.Parameters[i], actual[i].ParameterType.Name))
            {
                return false;
            }
        }

        return node.EndsWithWildcard || node.Parameters.Count == actual.Length;
    }

    /// <summary>匹配类型模式（段以 <c>.</c> 与 <c>..</c> 分隔，逐段比较）。</summary>
    /// <param name="pattern">模式。</param>
    /// <param name="type">目标类型。</param>
    /// <returns>匹配返回 <see langword="true"/>。</returns>
    private static bool MatchesTypePattern(PatternSegments pattern, Type type)
    {
        var fullName = type.FullName ?? type.Name;

        // `+` 子类型标记：剥掉后按类型赋值判断。
        if (pattern.Text.EndsWith('+'))
        {
            var baseName = pattern.Text[..^1];
            var baseType = TypeResolverForMatcher.Resolve(baseName);
            return baseType is not null && baseType.IsAssignableFrom(type);
        }

        // 段列表里没有 .. 时，退化为「短名或全名」匹配即可，
        // 这覆盖 `*Service`、`My.Ns.Service` 两类常见写法。
        if (!pattern.Segments.Contains(".."))
        {
            return MatchesNamePattern(pattern, type.Name)
                || MatchesNamePattern(pattern, fullName);
        }

        return MatchesSegments(pattern.Segments, SplitTypeName(fullName));
    }

    /// <summary>匹配名称模式（支持 <c>*</c> 通配，忽略大小写）。</summary>
    /// <param name="pattern">模式。</param>
    /// <param name="value">实际名称。</param>
    /// <returns>匹配返回 <see langword="true"/>。</returns>
    private static bool MatchesNamePattern(PatternSegments pattern, string value)
    {
        if (!pattern.Text.Contains('*', StringComparison.Ordinal))
        {
            return string.Equals(pattern.Text, value, StringComparison.OrdinalIgnoreCase);
        }

        var regex = "^" + Regex.Escape(pattern.Text)
            .Replace("\\*", ".*", StringComparison.Ordinal) + "$";

        return Regex.IsMatch(value, regex, RegexOptions.IgnoreCase, RegexTimeout);
    }

    /// <summary>按段比较，处理 <c>..</c> 的任意层级语义。</summary>
    private static bool MatchesSegments(IReadOnlyList<string> pattern, IReadOnlyList<string> actual)
    {
        var p = 0;
        var a = 0;

        while (p < pattern.Count)
        {
            if (pattern[p] == "..")
            {
                // `..` 在末尾：匹配剩余任意段（包括零段）。
                if (p == pattern.Count - 1)
                {
                    return true;
                }

                // 尝试把 `..` 展开成 0..N 段，逐个递归。
                for (var skip = 0; a + skip <= actual.Count; skip++)
                {
                    if (MatchesSegments(
                        pattern.Skip(p + 1).ToArray(),
                        actual.Skip(a + skip).ToArray()))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (a >= actual.Count)
            {
                return false;
            }

            if (!MatchesSegment(pattern[p], actual[a]))
            {
                return false;
            }

            p++;
            a++;
        }

        return a == actual.Count;
    }

    private static bool MatchesSegment(string pattern, string actual)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return string.Equals(pattern, actual, StringComparison.Ordinal);
        }

        var regex = "^" + Regex.Escape(pattern)
            .Replace("\\*", ".*", StringComparison.Ordinal) + "$";

        return Regex.IsMatch(actual, regex, RegexOptions.IgnoreCase, RegexTimeout);
    }

    private static string[] SplitTypeName(string fullName)
        => fullName.Split('.', StringSplitOptions.RemoveEmptyEntries);

    private static bool HasAnnotation(MemberInfo member, PatternSegments pattern)
    {
        foreach (var attribute in member.GetCustomAttributesData())
        {
            var attributeType = attribute.AttributeType;
            if (MatchesAttributeType(pattern, attributeType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 匹配注解类型，兼容「写不写 Attribute 后缀」两种写法。
    /// </summary>
    /// <param name="pattern">模式。</param>
    /// <param name="attributeType">实际注解类型。</param>
    /// <returns>匹配返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// .NET 的注解类型按约定以 <c>Attribute</c> 结尾，但用户写切入点时通常省略它
    /// （<c>@annotation(Audited)</c>）。两种都接受，避免为了写对表达式去记后缀。
    /// </remarks>
    private static bool MatchesAttributeType(PatternSegments pattern, Type attributeType)
    {
        if (MatchesNamePattern(pattern, attributeType.Name)
            || MatchesNamePattern(pattern, attributeType.FullName ?? attributeType.Name))
        {
            return true;
        }

        // 补上或去掉 Attribute 后缀再试一次。
        const string suffix = "Attribute";
        if (attributeType.Name.EndsWith(suffix, StringComparison.Ordinal))
        {
            var shortName = attributeType.Name[..^suffix.Length];
            return MatchesNamePattern(pattern, shortName);
        }

        return MatchesNamePattern(pattern, attributeType.Name + suffix);
    }

    private static bool HasAnnotation(Type type, PatternSegments pattern)
    {
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (HasAnnotation((MemberInfo)current, pattern))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 最小类型解析：只处理 <c>+</c> 子类型需要的情况。
    /// </summary>
    private static class TypeResolverForMatcher
    {
        internal static Type? Resolve(string name)
        {
            var direct = Type.GetType(name, throwOnError: false);
            if (direct is not null)
            {
                return direct;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, throwOnError: false);
                if (type is not null)
                {
                    return type;
                }
            }

            // 短名：在已加载程序集里扫一遍。
            if (!name.Contains('.', StringComparison.Ordinal))
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try
                    {
                        types = assembly.GetTypes();
                    }
                    catch (ReflectionTypeLoadException ex)
                    {
                        types = ex.Types.OfType<Type>().ToArray();
                    }

                    var match = types.FirstOrDefault(
                        type => string.Equals(type.Name, name, StringComparison.Ordinal));
                    if (match is not null)
                    {
                        return match;
                    }
                }
            }

            return null;
        }
    }
}
