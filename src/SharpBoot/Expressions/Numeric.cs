namespace SharpBoot.Expressions;

/// <summary>
/// 数值提升与比较规则。
/// </summary>
/// <remarks>
/// <para>
/// 提升顺序（由低到高）：<see cref="int"/> → <see cref="long"/> → <see cref="decimal"/>
/// → <see cref="double"/>。任一侧是 <c>double</c> 就用 <c>double</c>，
/// 因为它是唯一能容纳 <c>decimal</c> 全部范围又不丢失有效位的「最宽」类型。
/// </para>
/// <para>
/// 刻意不像 C# 那样区分 <c>float</c>：表达式里的浮点字面量统一解析为 <c>double</c>，
/// 引入 <c>float</c> 只会让「为什么 0.1+0.2 不相等」的问题更早出现。
/// </para>
/// </remarks>
internal static class Numeric
{
    /// <summary>判断是否为数值类型。</summary>
    /// <param name="value">值。</param>
    /// <returns>是数值返回 <see langword="true"/>。</returns>
    internal static bool IsNumeric(object? value)
        => value is sbyte or byte or short or ushort or int or uint or long or ulong
            or float or double or decimal;

    /// <summary>取提升后的公共类型。</summary>
    /// <param name="left">左值。</param>
    /// <param name="right">右值。</param>
    /// <returns>参与计算时使用的类型。</returns>
    /// <exception cref="ExpressionEvaluationException">任一值不是数值。</exception>
    internal static Type Promote(object left, object right)
    {
        var leftType = TypeOf(left);
        var rightType = TypeOf(right);

        if (leftType == typeof(decimal) || rightType == typeof(decimal))
        {
            return typeof(decimal);
        }

        if (leftType == typeof(double) || rightType == typeof(double))
        {
            return typeof(double);
        }

        if (leftType == typeof(long) || rightType == typeof(long)
            || leftType == typeof(ulong) || rightType == typeof(ulong))
        {
            return typeof(long);
        }

        return typeof(int);
    }

    private static Type TypeOf(object value) => value switch
    {
        decimal => typeof(decimal),
        double => typeof(double),
        float => typeof(double),
        ulong => typeof(long),
        long => typeof(long),
        _ => typeof(int),
    };

    /// <summary>按指定类型转换数值。</summary>
    /// <param name="value">值。</param>
    /// <param name="type">目标类型。</param>
    /// <returns>转换后的值。</returns>
    internal static object Convert(object value, Type type)
    {
        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type == typeof(long))
        {
            return System.Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return System.Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>按提升规则比较两个数值。</summary>
    /// <param name="left">左值。</param>
    /// <param name="right">右值。</param>
    /// <returns>负、零或正。</returns>
    internal static int Compare(object left, object right)
    {
        var type = Promote(left, right);

        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(left).CompareTo(System.Convert.ToDecimal(right));
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left).CompareTo(System.Convert.ToDouble(right));
        }

        return System.Convert.ToInt64(left).CompareTo(System.Convert.ToInt64(right));
    }

    /// <summary>判断两个数值是否相等（按提升规则比较值而非类型）。</summary>
    /// <param name="left">左值。</param>
    /// <param name="right">右值。</param>
    /// <returns>相等返回 <see langword="true"/>。</returns>
    internal static bool AreEqual(object left, object right) => Compare(left, right) == 0;
}
