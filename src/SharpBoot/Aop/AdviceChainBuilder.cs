using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 带顺序的通知条目。
/// </summary>
/// <param name="Advice">通知。</param>
/// <param name="Order">顺序值，小者在外层。</param>
/// <param name="Name">可读名称，用于诊断与日志。</param>
public sealed record OrderedAdvice(IAspectAdvice Advice, int Order, string? Name = null);

/// <summary>
/// 把带顺序的通知组装成由外到内的链。
/// </summary>
/// <remarks>
/// <para>
/// 排序规则：<see cref="OrderedAdvice.Order"/> 升序；同值时保持传入顺序（稳定排序）。
/// 顺序值小者在外层，因此先执行、后收尾——与 Spring 的 <c>@Order</c> 一致。
/// </para>
/// <para>
/// 链本身不区分通知种类：Before/Around/After 的语义由各自实现决定
/// （见 <see cref="AspectAdvices"/>）。这样链构建只负责排序，逻辑不重复。
/// </para>
/// </remarks>
public static class AdviceChainBuilder
{
    /// <summary>构建通知链。</summary>
    /// <param name="advices">带顺序的通知。</param>
    /// <returns>按外到内排列的通知列表。</returns>
    public static IReadOnlyList<IAspectAdvice> Build(IEnumerable<OrderedAdvice> advices)
    {
        ArgumentNullException.ThrowIfNull(advices);

        return advices
            .OrderBy(static advice => advice.Order)
            .ThenBy(static advice => advice.Name ?? string.Empty, StringComparer.Ordinal)
            .Select(static advice => advice.Advice)
            .ToList();
    }

    /// <summary>构建通知链，便于直接传入 <see cref="IProxyFactory.Create"/>。</summary>
    /// <param name="advices">通知，按传入顺序、全部使用默认顺序值。</param>
    /// <returns>通知链。</returns>
    public static IReadOnlyList<IAspectAdvice> Build(params IAspectAdvice[] advices)
    {
        ArgumentNullException.ThrowIfNull(advices);

        return advices
            .Select((advice, index) => new OrderedAdvice(advice, index))
            .OrderBy(static advice => advice.Order)
            .Select(static advice => advice.Advice)
            .ToList();
    }
}
