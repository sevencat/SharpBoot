namespace SharpBoot.Expressions;

/// <summary>
/// 集合聚合函数的名称集合。
/// </summary>
/// <remarks>
/// 单独抽出来是因为解析器与求值器都要判断「这个名字是不是聚合函数」：
/// 解析器用它决定要不要生成 <see cref="AggregationNode"/> 候选，
/// 求值器用它决定「实例方法找不到时是否退化为聚合」。
/// 两处各写一份字符串列表迟早会不同步。
/// </remarks>
internal static class AggregationFunctions
{
    /// <summary>判断是否为已知的聚合函数名。</summary>
    /// <param name="name">函数名，大小写不敏感。</param>
    /// <returns>是聚合函数返回 <see langword="true"/>。</returns>
    internal static bool IsKnown(string name)
        => name.ToLowerInvariant() is "count" or "sum" or "average" or "min" or "max"
            or "nonnull" or "distinct" or "sort";
}
