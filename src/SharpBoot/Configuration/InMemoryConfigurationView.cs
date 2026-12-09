using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 基于内存字典的配置视图，用于测试、示例与不依赖任何配置库的场景。
/// </summary>
/// <remarks>
/// <para>
/// 键同时接受 <c>:</c>、<c>.</c> 与 <c>__</c> 作为层级分隔符，因此
/// <c>app.name</c>、<c>app:name</c>、<c>app__name</c> 都能命中同一项。
/// </para>
/// <para>
/// 大小写不敏感，且**忽略连字符与下划线的差异**：<c>retry-count</c>、<c>retryCount</c>
/// 与 <c>retry_count</c> 互为等价写法（对齐 Spring 的 relaxed binding）。精确写法优先。
/// </para>
/// </remarks>
public sealed class InMemoryConfigurationView : IConfigurationView
{
    private readonly Dictionary<string, string?> _values;
    private readonly Dictionary<string, string> _looseIndex;

    /// <summary>创建空视图。</summary>
    public InMemoryConfigurationView()
        : this([])
    {
    }

    /// <summary>用键值对创建视图。</summary>
    /// <param name="values">配置项；键可用 <c>:</c>、<c>.</c> 或 <c>__</c> 分隔层级。</param>
    public InMemoryConfigurationView(IEnumerable<KeyValuePair<string, string?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        _values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in values)
        {
            _values[ConfigurationKey.NormalizePath(pair.Key)] = pair.Value;
        }

        // 宽松索引：让 retry-count / retryCount / retry_count 指向同一项。
        // 按 Ordinal 遍历后 TryAdd，使「同时存在多种写法」时命中的是确定的那一个，
        // 而不是取决于调用方传入的顺序。
        _looseIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _values.Keys.OrderBy(static key => key, StringComparer.Ordinal))
        {
            _looseIndex.TryAdd(ConfigurationKey.ToLoose(path), path);
        }
    }

    /// <summary>用可变字典创建视图的快捷方式。</summary>
    /// <param name="values">配置项。</param>
    /// <returns>视图。</returns>
    public static InMemoryConfigurationView FromDictionary(IDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new InMemoryConfigurationView(values);
    }

    /// <summary>空视图的单例。</summary>
    public static InMemoryConfigurationView Empty { get; } = new();

    /// <inheritdoc />
    public string? GetValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var normalized = ConfigurationKey.NormalizePath(key);
        if (_values.TryGetValue(normalized, out var exact))
        {
            return exact;
        }

        // 宽松兜底：只改单词分隔风格时也能命中。
        return _looseIndex.TryGetValue(ConfigurationKey.ToLoose(normalized), out var actual)
            ? _values.GetValueOrDefault(actual)
            : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var prefix = ConfigurationKey.NormalizePath(key);
        var children = new List<string>();

        // 精确前缀优先。
        var prefixWithSeparator = prefix.Length == 0 ? string.Empty : prefix + ConfigurationKey.PathSeparator;
        foreach (var candidate in _values.Keys)
        {
            if (candidate.Length <= prefixWithSeparator.Length
                || !candidate.StartsWith(prefixWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AddChild(children, FirstSegment(candidate[prefixWithSeparator.Length..]));
        }

        // 宽松兜底：父路径写成另一种风格时也要能找到子节点。
        if (children.Count == 0 && prefix.Length > 0)
        {
            foreach (var candidate in _values.Keys)
            {
                if (TryMatchLoosePrefix(candidate, prefix, out var remainder) && remainder.Length > 0)
                {
                    AddChild(children, FirstSegment(remainder));
                }
            }
        }

        return children;
    }

    private static void AddChild(List<string> children, string child)
    {
        if (child.Length > 0 && !children.Contains(child, StringComparer.OrdinalIgnoreCase))
        {
            children.Add(child);
        }
    }

    private static string FirstSegment(string remainder)
    {
        var separator = remainder.IndexOf(ConfigurationKey.PathSeparator, StringComparison.Ordinal);
        return separator < 0 ? remainder : remainder[..separator];
    }

    /// <summary>
    /// 判断路径是否以指定层级前缀宽松匹配，并给出余下部分的起点。
    /// </summary>
    /// <param name="candidate">候选路径（已归一化）。</param>
    /// <param name="prefix">前缀（已归一化）。</param>
    /// <param name="remainder">匹配成功时余下的路径（不含分隔符）。</param>
    /// <returns>匹配且存在余下层级时返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 逐段比较而不是比较宽松化的整串：整串比较会把 <c>a:b</c> 与 <c>ab</c> 混为一谈，
    /// 而 <c>:</c> 是层级分隔，绝不能忽略。
    /// </remarks>
    private static bool TryMatchLoosePrefix(string candidate, string prefix, out string remainder)
    {
        remainder = string.Empty;

        var candidateSegments = candidate.Split(ConfigurationKey.PathSeparator);
        var prefixSegments = prefix.Split(ConfigurationKey.PathSeparator);

        if (candidateSegments.Length <= prefixSegments.Length)
        {
            return false;
        }

        for (var i = 0; i < prefixSegments.Length; i++)
        {
            if (!ConfigurationKey.LooselyEquals(candidateSegments[i], prefixSegments[i]))
            {
                return false;
            }
        }

        remainder = string.Join(ConfigurationKey.PathSeparator, candidateSegments[prefixSegments.Length..]);
        return true;
    }
}
