namespace SharpBoot.Expressions;

/// <summary>
/// 模板求值结果。
/// </summary>
/// <param name="Value">求值结果。</param>
/// <param name="IsSingleExpression">
/// 整段文本是否只由一个表达式构成。为 <see langword="true"/> 时调用方应当按目标类型转换，
/// 否则结果已经是拼接好的字符串。
/// </param>
public readonly record struct TemplateResult(object? Value, bool IsSingleExpression);

/// <summary>
/// <c>#{...}</c> 模板解析：处理「表达式出现在字符串任意位置」的写法。
/// </summary>
/// <remarks>
/// <para>
/// 语义（docs/decisions.md §6.3）：
/// </para>
/// <list type="bullet">
/// <item><c>"#{expr}"</c>：整串只有一个表达式，返回值本身（保留原始类型）。</item>
/// <item><c>"abc-#{expr}-def"</c>：文本模板，表达式结果按文本拼进字符串。</item>
/// <item><c>"#{a}#{b}"</c>：多个表达式算文本模板，即便没有字面量部分。</item>
/// </list>
/// <para>
/// <c>#</c> 后必须紧跟 <c>{</c> 才算表达式起始；<c>#name</c> 这种变量引用只在表达式内部有效，
/// 在模板文本里保持原样，避免把「以 # 开头的普通文本」误当表达式。
/// </para>
/// <para>
/// 嵌套花括号（表达式里含内联字典 <c>#{'a':1}</c>）要靠计数匹配，
/// 不能简单找第一个 <c>}</c>。
/// </para>
/// </remarks>
public static class ExpressionTemplate
{
    /// <summary>表达式起始标记。</summary>
    public const string OpenMarker = "#{";

    /// <summary>表达式结束标记。</summary>
    public const string CloseMarker = "}";

    /// <summary>判断文本里是否含有表达式标记。</summary>
    /// <param name="text">文本。</param>
    /// <returns>含有返回 <see langword="true"/>。</returns>
    public static bool ContainsExpression(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains(OpenMarker, StringComparison.Ordinal);
    }

    /// <summary>
    /// 把文本切分为「字面片段」与「表达式片段」。
    /// </summary>
    /// <param name="text">模板文本。</param>
    /// <returns>片段序列；不含表达式时返回单个字面片段。</returns>
    /// <exception cref="ExpressionSyntaxException">标记未闭合。</exception>
    public static IReadOnlyList<TemplateSegment> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var segments = new List<TemplateSegment>();
        var cursor = 0;

        while (cursor < text.Length)
        {
            var start = text.IndexOf(OpenMarker, cursor, StringComparison.Ordinal);
            if (start < 0)
            {
                segments.Add(TemplateSegment.Literal(text[cursor..]));
                break;
            }

            if (start > cursor)
            {
                segments.Add(TemplateSegment.Literal(text[cursor..start]));
            }

            var contentStart = start + OpenMarker.Length;
            var end = FindClosingBrace(text, contentStart);

            if (end < 0)
            {
                throw new ExpressionSyntaxException(text, start, "表达式标记未闭合，缺少 '}'");
            }

            segments.Add(TemplateSegment.Expression(text[contentStart..end], start));
            cursor = end + CloseMarker.Length;
        }

        return segments;
    }

    /// <summary>
    /// 找出与开标记匹配的闭花括号位置，正确处理嵌套。
    /// </summary>
    /// <param name="text">文本。</param>
    /// <param name="start">内容起始下标。</param>
    /// <returns>匹配的 <c>}</c> 下标；找不到返回 -1。</returns>
    private static int FindClosingBrace(string text, int start)
    {
        var depth = 1;
        var inString = false;

        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];

            // 单引号字符串里的花括号不参与配对，否则 #{'}'} 会被截断。
            if (ch == '\'')
            {
                if (inString && i + 1 < text.Length && text[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                inString = !inString;
                continue;
            }

            if (inString)
            {
                continue;
            }

            if (ch == '{')
            {
                depth++;
            }
            else if (ch == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// 只剥掉最外层 <c>#{}</c>，用于「整串是单个表达式」的场景。
    /// </summary>
    /// <param name="text">文本。</param>
    /// <returns>内部表达式；不是单个表达式包裹时返回 <see langword="null"/>。</returns>
    public static string? UnwrapSingle(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!text.StartsWith(OpenMarker, StringComparison.Ordinal))
        {
            return null;
        }

        var end = FindClosingBrace(text, OpenMarker.Length);
        if (end < 0 || end + CloseMarker.Length != text.Length)
        {
            return null;
        }

        return text[(OpenMarker.Length)..end];
    }
}

/// <summary>
/// 模板片段。
/// </summary>
/// <param name="Text">字面文本或表达式内容。</param>
/// <param name="IsExpression">是否为表达式片段。</param>
/// <param name="Position">在原始文本中的起始下标；字面片段也有位置，便于报错。</param>
public readonly record struct TemplateSegment(string Text, bool IsExpression, int Position)
{
    /// <summary>创建字面片段。</summary>
    /// <param name="text">字面文本。</param>
    /// <returns>片段。</returns>
    public static TemplateSegment Literal(string text) => new(text, false, -1);

    /// <summary>创建表达式片段。</summary>
    /// <param name="expression">表达式内容。</param>
    /// <param name="position">起始位置。</param>
    /// <returns>片段。</returns>
    public static TemplateSegment Expression(string expression, int position)
        => new(expression, true, position);
}
