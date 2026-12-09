using System.Reflection;

namespace SharpBoot.Expressions;

/// <summary>
/// 重载决议：把实参匹配到唯一的方法或构造器。
/// </summary>
/// <remarks>
/// <para>
/// 规则刻意保守：先找「参数类型全部可直接接受」的候选，多个候选取参数最具体的；
/// 仍无法唯一确定时报错并列出候选，而不是随便挑一个。
/// </para>
/// <para>
/// 表达式里的实参通常是字符串与数字，若允许隐式转换（字符串 → int 等），
/// 很容易出现「两个候选都能接受」的歧义，结果取决于反射顺序——这比直接报错难查得多。
/// 因此只在必要时才做数值提升与 <c>Convert.ChangeType</c> 兜底。
/// </para>
/// </remarks>
internal static class OverloadResolver
{
    /// <summary>选择匹配的方法。</summary>
    /// <param name="candidates">同名同参数个数的候选。</param>
    /// <param name="arguments">实参。</param>
    /// <param name="description">用于错误消息的描述，如「类型 X 上的方法 Y」。</param>
    /// <returns>选中的方法。</returns>
    /// <exception cref="ExpressionEvaluationException">无匹配或存在歧义。</exception>
    internal static MethodInfo SelectMethod(MethodInfo[] candidates, object?[] arguments, string description)
    {
        if (candidates.Length == 0)
        {
            throw new ExpressionEvaluationException($"{description}：找不到匹配的重载");
        }

        if (candidates.Length == 1)
        {
            return candidates[0];
        }

        var exact = candidates.Where(candidate => Accepts(candidate.GetParameters(), arguments)).ToArray();

        if (exact.Length == 1)
        {
            return exact[0];
        }

        if (exact.Length > 1)
        {
            // 多个可接受时，选「参数类型最具体」的那个：实参类型与形参类型逐个严格相同的优先。
            var best = exact
                .OrderByDescending(candidate => Specificity(candidate.GetParameters(), arguments))
                .ToArray();

            if (Specificity(best[0].GetParameters(), arguments)
                > Specificity(best[1].GetParameters(), arguments))
            {
                return best[0];
            }

            throw new ExpressionEvaluationException(
                $"{description}：存在多个匹配的重载（{DescribeCandidates(exact)}），"
                + "无法确定使用哪个；请显式转换参数类型");
        }

        throw new ExpressionEvaluationException(
            $"{description}：没有重载能接受实参（{DescribeArguments(arguments)}）；"
            + $"候选为 {DescribeCandidates(candidates)}");
    }

    /// <summary>选择匹配的构造器。</summary>
    /// <param name="constructors">构造器候选。</param>
    /// <param name="arguments">实参。</param>
    /// <param name="typeName">类型名，用于错误消息。</param>
    /// <returns>选中的构造器。</returns>
    internal static ConstructorInfo SelectConstructor(
        ConstructorInfo[] constructors,
        object?[] arguments,
        string typeName)
    {
        var matching = constructors
            .Where(candidate => Accepts(candidate.GetParameters(), arguments))
            .ToArray();

        if (matching.Length == 1)
        {
            return matching[0];
        }

        if (matching.Length == 0)
        {
            throw new ExpressionEvaluationException(
                $"类型 {typeName} 没有能接受实参（{DescribeArguments(arguments)}）的构造器");
        }

        throw new ExpressionEvaluationException(
            $"类型 {typeName} 有多个构造器能接受实参（{DescribeArguments(arguments)}），"
            + "无法确定使用哪个");
    }

    /// <summary>把实参转换为形参类型。</summary>
    /// <param name="parameters">形参。</param>
    /// <param name="arguments">实参；原地改写为转换后的值。</param>
    internal static void Coerce(ParameterInfo[] parameters, object?[] arguments)
    {
        for (var i = 0; i < parameters.Length; i++)
        {
            arguments[i] = CoerceValue(arguments[i], parameters[i].ParameterType, parameters[i].Name);
        }
    }

    private static object? CoerceValue(object? value, Type targetType, string? name)
    {
        if (value is null)
        {
            if (targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
            {
                throw new ExpressionEvaluationException(
                    $"参数 '{name}' 需要 {targetType.Name}，实际是 null");
            }

            return null;
        }

        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying.IsEnum)
        {
            return value is string text
                ? Enum.Parse(underlying, text, ignoreCase: true)
                : Enum.ToObject(underlying, value);
        }

        if (underlying.IsPrimitive || underlying == typeof(decimal))
        {
            try
            {
                return System.Convert.ChangeType(value, underlying, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
            {
                throw new ExpressionEvaluationException(
                    $"参数 '{name}' 无法从 {value.GetType().Name} 转换为 {underlying.Name}：{ex.Message}", ex);
            }
        }

        if (underlying == typeof(string))
        {
            return value is IFormattable formattable
                ? formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString();
        }

        throw new ExpressionEvaluationException(
            $"参数 '{name}' 无法从 {value.GetType().Name} 转换为 {underlying.Name}");
    }

    private static bool Accepts(ParameterInfo[] parameters, object?[] arguments)
    {
        if (parameters.Length != arguments.Length)
        {
            return false;
        }

        for (var i = 0; i < parameters.Length; i++)
        {
            if (!CanAccept(parameters[i].ParameterType, arguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanAccept(Type parameterType, object? argument)
    {
        if (argument is null)
        {
            return !parameterType.IsValueType || Nullable.GetUnderlyingType(parameterType) is not null;
        }

        if (parameterType.IsInstanceOfType(argument))
        {
            return true;
        }

        var underlying = Nullable.GetUnderlyingType(parameterType) ?? parameterType;

        // 数值之间允许提升；字符串到其它类型不允许（那会让重载决议变得不可预测）。
        if (underlying.IsPrimitive || underlying == typeof(decimal))
        {
            return argument is sbyte or byte or short or ushort or int or uint or long or ulong
                or float or double or decimal;
        }

        return underlying == typeof(string) && argument is IFormattable;
    }

    private static int Specificity(ParameterInfo[] parameters, object?[] arguments)
    {
        var score = 0;
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameterType = parameters[i].ParameterType;
            var argument = arguments[i];

            if (argument is not null && parameterType == argument.GetType())
            {
                score += 2;
            }
            else if (argument is not null && parameterType.IsAssignableFrom(argument.GetType()))
            {
                score += 1;
            }
        }

        return score;
    }

    private static string DescribeCandidates(IEnumerable<MethodBase> candidates)
        => string.Join(
            ", ",
            candidates.Select(static candidate => $"{candidate.Name}("
                + string.Join(", ", candidate.GetParameters().Select(static p => p.ParameterType.Name))
                + ")"));

    private static string DescribeArguments(object?[] arguments)
        => string.Join(", ", arguments.Select(static a => a is null ? "null" : a.GetType().Name));
}
