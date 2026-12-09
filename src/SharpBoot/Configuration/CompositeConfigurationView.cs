using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 把多个配置源叠加成一个视图：按 <see cref="ConfigurationSourceEntry.Order"/> 升序，
/// 后加载的来源覆盖先加载的。
/// </summary>
/// <remarks>
/// <para>
/// 查找策略：从<strong>末尾</strong>（优先级最高）向前找，第一个命中即返回。
/// 这与「后者覆盖前者」等价，但避免把全部来源复制进一个字典，热更新时也不必重建。
/// </para>
/// <para>
/// 子节点枚举需要合并所有来源的子节点并去重，顺序按来源顺序。
/// </para>
/// </remarks>
public sealed class CompositeConfigurationView : IConfigurationView
{
    private readonly List<ConfigurationSourceEntry> _sources;

    /// <summary>创建实例。</summary>
    /// <param name="sources">配置源；内部会按 <see cref="ConfigurationSourceEntry.Order"/> 排序。</param>
    public CompositeConfigurationView(IEnumerable<ConfigurationSourceEntry> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        _sources = [.. sources];
        _sources.Sort(static (left, right) => left.Order.CompareTo(right.Order));
    }

    /// <summary>按叠加顺序排列的来源列表。</summary>
    public IReadOnlyList<ConfigurationSourceEntry> Sources => _sources;

    /// <inheritdoc />
    public string? GetValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        for (var i = _sources.Count - 1; i >= 0; i--)
        {
            var value = _sources[i].View.GetValue(key);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in _sources)
        {
            foreach (var child in source.View.GetChildKeys(key))
            {
                if (seen.Add(child))
                {
                    merged.Add(child);
                }
            }
        }

        return merged;
    }

    /// <summary>
    /// 找出提供指定键的来源名，用于错误消息与排障。
    /// </summary>
    /// <param name="key">键路径。</param>
    /// <returns>来源名；没有任何来源提供该键时返回 <see langword="null"/>。</returns>
    public string? FindProvider(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        for (var i = _sources.Count - 1; i >= 0; i--)
        {
            if (_sources[i].View.GetValue(key) is not null)
            {
                return _sources[i].Name;
            }
        }

        return null;
    }

    /// <summary>返回便于日志使用的文本。</summary>
    /// <returns>叠加顺序的来源名列表。</returns>
    public override string ToString()
        => _sources.Count == 0
            ? "<无配置源>"
            : string.Join(" -> ", _sources.Select(static source => source.Name));
}
