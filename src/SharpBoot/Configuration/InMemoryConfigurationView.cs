using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 基于内存字典的配置视图，用于测试、示例与不依赖任何配置库的场景。
/// </summary>
/// <remarks>
/// <para>
/// 键同时接受 <c>:</c> 与 <c>.</c> 作为分隔符，读取时先归一化为 <c>:</c> 再查找，
/// 因此 <c>app.name</c>、<c>app:name</c>、<c>app__name</c> 都能命中同一项。
/// </para>
/// <para>
/// 大小写不敏感，与常见配置系统一致。
/// </para>
/// </remarks>
public sealed class InMemoryConfigurationView : IConfigurationView
{
    private readonly Dictionary<string, string?> _values;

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
            _values[Normalize(pair.Key)] = pair.Value;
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

        return _values.TryGetValue(Normalize(key), out var value) ? value : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var prefix = Normalize(key);
        var prefixWithSeparator = prefix.Length == 0 ? string.Empty : prefix + ":";
        var children = new List<string>();

        foreach (var candidate in _values.Keys)
        {
            if (candidate.Length <= prefixWithSeparator.Length)
            {
                continue;
            }

            if (!candidate.StartsWith(prefixWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var remainder = candidate[prefixWithSeparator.Length..];
            var separator = remainder.IndexOf(':', StringComparison.Ordinal);
            var child = separator < 0 ? remainder : remainder[..separator];

            if (!children.Contains(child, StringComparer.OrdinalIgnoreCase))
            {
                children.Add(child);
            }
        }

        return children;
    }

    /// <summary>
    /// 把键归一化为以 <c>:</c> 分隔的形式。
    /// </summary>
    /// <param name="key">原始键。</param>
    /// <returns>归一化结果。</returns>
    private static string Normalize(string key)
    {
        if (key.Length == 0)
        {
            return string.Empty;
        }

        return key.Replace("__", ":", StringComparison.Ordinal)
            .Replace('.', ':');
    }
}
