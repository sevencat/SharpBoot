namespace SharpBoot.Configuration;

/// <summary>
/// 配置键的归一化与宽松匹配规则。
/// </summary>
/// <remarks>
/// <para>
/// 两层规则，刻意分开：
/// </para>
/// <list type="number">
/// <item><b>路径归一化</b>（<see cref="NormalizePath"/>）：把 <c>__</c> 与 <c>.</c> 折叠成 <c>:</c>。
/// 这是既有行为，不改变键的语义，只统一分隔符写法。</item>
/// <item><b>宽松匹配</b>（<see cref="LooselyEquals"/>）：忽略大小写、连字符与下划线。
/// 让 <c>retry-count</c>、<c>retryCount</c>、<c>retry_count</c> 指向同一项，
/// 对齐 Spring 的 relaxed binding。</item>
/// </list>
/// <para>
/// <b><c>:</c> 从不被忽略</b>：它是层级分隔，<c>app.name</c> 与 <c>appname</c> 必须是两个不同的键。
/// 宽松匹配只在同一层级内比较单段。
/// </para>
/// </remarks>
internal static class ConfigurationKey
{
    /// <summary>层级分隔符。</summary>
    internal const char PathSeparator = ':';

    /// <summary>
    /// 把 <c>__</c> 与 <c>.</c> 折叠成 <c>:</c>。
    /// </summary>
    /// <param name="key">原始键。</param>
    /// <returns>以 <c>:</c> 分层的键。</returns>
    /// <remarks>
    /// 顺序不能反：<c>__</c> 必须先于 <c>.</c> 处理，否则 <c>a.b__c</c> 这类混合写法会被拆错。
    /// </remarks>
    internal static string NormalizePath(string key)
    {
        if (key.Length == 0)
        {
            return string.Empty;
        }

        return key.Replace("__", ":", StringComparison.Ordinal).Replace('.', PathSeparator);
    }

    /// <summary>
    /// 判断两段键是否「宽松相等」：忽略大小写、<c>-</c> 与 <c>_</c>。
    /// </summary>
    /// <param name="left">左值（单段，不含 <c>:</c>）。</param>
    /// <param name="right">右值（单段，不含 <c>:</c>）。</param>
    /// <returns>等价返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 逐字符比较并跳过分隔符，避免为每次比较分配字符串。键通常很短，这样最省。
    /// </remarks>
    internal static bool LooselyEquals(string left, string right)
    {
        var i = 0;
        var j = 0;

        while (true)
        {
            while (i < left.Length && IsWordSeparator(left[i]))
            {
                i++;
            }

            while (j < right.Length && IsWordSeparator(right[j]))
            {
                j++;
            }

            if (i >= left.Length || j >= right.Length)
            {
                break;
            }

            if (char.ToUpperInvariant(left[i]) != char.ToUpperInvariant(right[j]))
            {
                return false;
            }

            i++;
            j++;
        }

        // 尾部可能还剩分隔符，跳过后两侧都必须到底。
        while (i < left.Length && IsWordSeparator(left[i]))
        {
            i++;
        }

        while (j < right.Length && IsWordSeparator(right[j]))
        {
            j++;
        }

        return i >= left.Length && j >= right.Length;
    }

    /// <summary>
    /// 把整条路径转成宽松形式：删除 <c>-</c> 与 <c>_</c>，保留 <c>:</c>。
    /// </summary>
    /// <param name="path">已归一化的路径。</param>
    /// <returns>用于宽松索引的键。</returns>
    /// <remarks>
    /// 调用前必须先用 <see cref="NormalizePath"/> 处理，否则 <c>__</c> 会被当成两个下划线删掉、丢掉层级。
    /// 大小写不敏感由字典的比较器负责，这里不改大小写。
    /// </remarks>
    internal static string ToLoose(string path)
    {
        if (path.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(path.Length);
        foreach (var ch in path)
        {
            if (!IsWordSeparator(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static bool IsWordSeparator(char ch) => ch is '-' or '_';
}
