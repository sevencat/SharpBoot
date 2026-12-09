using SharpBoot.Abstractions;

namespace SharpBoot.Expressions;

/// <summary>
/// 带安全策略的模板求值器：把 <c>#{...}</c> 与字面文本混合的写法求值成结果。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="DefaultExpressionEngine"/> 的分工：引擎只负责「一个表达式」的解析与求值，
/// 本类负责「模板文本」的切分、拼接与结果类型判定。
/// 这样表达式引擎可以独立替换，模板语义保持稳定。
/// </para>
/// <para>
/// 结果类型：整串只有一个表达式时返回该表达式的原始值（交给调用方按目标类型转换），
/// 否则返回拼接后的字符串。这个区分很重要——<c>#{2 + 3}</c> 应当得到 <c>int 5</c>，
/// 而 <c>"n=#{2 + 3}"</c> 应当得到 <c>"n=5"</c>。
/// </para>
/// </remarks>
public sealed class ExpressionTemplateEvaluator
{
    private static readonly System.Globalization.CultureInfo Invariant =
        System.Globalization.CultureInfo.InvariantCulture;

    private readonly IExpressionEngine _engine;
    private readonly ExpressionOptions _options;

    /// <summary>创建实例。</summary>
    /// <param name="engine">表达式引擎。</param>
    /// <param name="options">安全策略；为 <see langword="null"/> 时使用默认策略。</param>
    public ExpressionTemplateEvaluator(IExpressionEngine engine, ExpressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _options = options ?? new ExpressionOptions();
    }

    /// <summary>安全策略。</summary>
    public ExpressionOptions Options => _options;

    /// <summary>
    /// 求值模板文本。
    /// </summary>
    /// <param name="text">模板文本。</param>
    /// <param name="context">求值上下文。</param>
    /// <returns>结果与「是否为单一表达式」标记。</returns>
    /// <exception cref="ExpressionEvaluationException">求值失败或超出限制。</exception>
    public TemplateResult Evaluate(string text, IExpressionContext context)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(context);

        _options.Validate(text);

        if (!ExpressionTemplate.ContainsExpression(text))
        {
            // 没有表达式标记的文本原样返回，交由调用方按目标类型转换。
            return new TemplateResult(text, IsSingleExpression: true);
        }

        // 切分时的语法错误（未闭合标记）也包成求值异常，
        // 让调用方只需处理 ExpressionEvaluationException 一种类型。
        IReadOnlyList<TemplateSegment> segments;
        try
        {
            segments = ExpressionTemplate.Split(text);
        }
        catch (ExpressionSyntaxException ex)
        {
            throw new ExpressionEvaluationException($"模板切分失败：{ex.Message}", ex);
        }

        var expressions = segments.Count(static segment => segment.IsExpression);
        // 单一表达式且没有字面量：返回原始值。
        if (expressions == 1 && segments.Count == 1)
        {
            var segment = segments[0];
            return new TemplateResult(EvaluateExpression(segment, context), IsSingleExpression: true);
        }

        // 其余情况拼成字符串。
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var segment in segments)
        {
            if (segment.IsExpression)
            {
                builder.Append(ToText(EvaluateExpression(segment, context)));
            }
            else
            {
                builder.Append(segment.Text);
            }
        }

        return new TemplateResult(builder.ToString(), IsSingleExpression: false);
    }

    private object? EvaluateExpression(TemplateSegment segment, IExpressionContext context)
    {
        try
        {
            return _engine.Evaluate(segment.Text, context);
        }
        catch (ExpressionException ex)
        {
            throw new ExpressionEvaluationException(
                $"模板第 {segment.Position} 个字符处的表达式 '{segment.Text}' 求值失败：{ex.Message}", ex);
        }
    }

    private static string ToText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        IFormattable formattable => formattable.ToString(null, Invariant),
        _ => value.ToString() ?? string.Empty,
    };
}
