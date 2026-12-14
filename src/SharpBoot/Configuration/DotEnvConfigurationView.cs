using System.Text;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// <c>.env</c> 文件（dotenv）解析后的配置视图。
/// </summary>
/// <remarks>
/// <para>
/// 纯文本解析、零第三方依赖，因此放在门面里而不在可选适配包中：
/// 没有 Microsoft.Extensions.Configuration 也能用 <c>.env</c>。
/// </para>
/// <para>
/// 支持的语法：
/// </para>
/// <list type="bullet">
/// <item><c>KEY=VALUE</c>，键允许字母、数字、下划线与点；</item>
/// <item>整行注释 <c># ...</c> 与行尾注释 <c>VALUE # 注释</c>（未加引号时）；</item>
/// <item>可选 <c>export</c> 前缀，与 shell 习惯兼容；</item>
/// <item>单引号包裹：内容原样保留；双引号包裹：支持 <c>\n</c> <c>\t</c> <c>\"</c> <c>\\</c>；</item>
/// <item>值中的 <c>${NAME}</c> 引用同一文件中先前定义的键（不递归解析未定义者，保持字面量）。</item>
/// </list>
/// <para>
/// 键查找三级：先按原名（大小写不敏感），再按「<c>app.name</c> → <c>APP_NAME</c>」的标准转换，
/// 最后做宽松匹配（忽略 <c>-</c> 与 <c>_</c>）。因此 <c>APP_NAME=booking</c> 能被
/// <c>${app.name}</c> 命中，<c>APP_RETRY_COUNT=5</c> 也能被 <c>${app.retryCount}</c> 命中。
/// </para>
/// </remarks>
public sealed class DotEnvConfigurationView : IConfigurationView
{
    private readonly Dictionary<string, string> _values;

    private DotEnvConfigurationView(Dictionary<string, string> values) => _values = values;

    /// <summary>空视图。</summary>
    public static DotEnvConfigurationView Empty { get; } = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// 全部条目（原始键名 → 值，大小写不敏感）。
    /// </summary>
    /// <remarks>
    /// 供需要枚举来源键的集成方使用，例如把 <c>.env</c> 接入
    /// <c>Microsoft.Extensions.Configuration</c> 时构建子节点索引。
    /// </remarks>
    public IReadOnlyDictionary<string, string> Entries => _values;

    /// <summary>解析 dotenv 文本。</summary>
    /// <param name="text">文件内容。</param>
    /// <returns>配置视图。</returns>
    public static DotEnvConfigurationView Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (trimmed.StartsWith("export ", StringComparison.Ordinal))
            {
                trimmed = trimmed["export ".Length..].TrimStart();
            }

            var separator = trimmed.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                // 没有等号或键为空：忽略该行而不是报错，dotenv 文件的容错惯例。
                continue;
            }

            var key = trimmed[..separator].Trim();
            if (!IsValidKey(key))
            {
                continue;
            }

            var raw = trimmed[(separator + 1)..].Trim();
            values[key] = Unquote(raw, values);
        }

        return values.Count == 0 ? Empty : new DotEnvConfigurationView(values);
    }

    /// <summary>解析 dotenv 文件的各行。</summary>
    /// <param name="lines">行内容。</param>
    /// <returns>配置视图。</returns>
    public static DotEnvConfigurationView ParseLines(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Parse(string.Join('\n', lines));
    }

    /// <summary>读取并解析 dotenv 文件。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>配置视图；文件不存在时返回 <see langword="null"/>。</returns>
    /// <exception cref="IOException">读取失败。</exception>
    public static DotEnvConfigurationView? Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!File.Exists(path))
        {
            return null;
        }

        return Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    /// <inheritdoc />
    public string? GetValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (_values.TryGetValue(key, out var direct))
        {
            return direct;
        }

        var normalized = EnvironmentConfigurationView.Normalize(key);
        if (normalized != key && _values.TryGetValue(normalized, out var byName))
        {
            return byName;
        }

        // 宽松兜底：APP_RETRY_COUNT 也能被 retryCount 命中（dotenv 的键可枚举，能做得比环境变量层更多）。
        foreach (var pair in _values)
        {
            if (ConfigurationKey.LooselyEquals(pair.Key, key)
                || ConfigurationKey.LooselyEquals(pair.Key, normalized))
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// dotenv 是扁平结构：允许点号写键（<c>app.name=x</c>），按点号视为层级。
    /// 按前缀读取时请把键写成叶子形式。
    /// </remarks>
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var children = new List<string>();
        if (key.Length == 0)
        {
            // 根：返回每个键的第一段。
            foreach (var candidate in _values.Keys)
            {
                AddChild(children, FirstSegment(candidate));
            }

            return children;
        }

        // 精确前缀：app.name 在查询 app 时贡献子节点 name。
        var prefix = key + ".";
        foreach (var candidate in _values.Keys)
        {
            if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                AddChild(children, FirstSegment(candidate[prefix.Length..]));
            }
        }

        if (children.Count > 0)
        {
            return children;
        }

        // 宽松兜底：父路径写过另一种风格（app.retry vs app_retry）时也要能找到子节点。
        var prefixSegments = key.Split([':', '.']);
        foreach (var candidate in _values.Keys)
        {
            var segments = candidate.Split('.');
            if (segments.Length <= prefixSegments.Length)
            {
                continue;
            }

            var matched = true;
            for (var i = 0; i < prefixSegments.Length; i++)
            {
                if (!ConfigurationKey.LooselyEquals(segments[i], prefixSegments[i]))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                AddChild(children, segments[prefixSegments.Length]);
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

    /// <summary>取路径的第一段（dotenv 用 <c>.</c> 表示层级）。</summary>
    /// <param name="remainder">键或键的余下部分。</param>
    /// <returns>第一段。</returns>
    private static string FirstSegment(string remainder)
    {
        var dot = remainder.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? remainder : remainder[..dot];
    }

    private static bool IsValidKey(string key)
        => key.All(static ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or '-' || ch > 127);

    private static string Unquote(string raw, Dictionary<string, string> defined)
    {
        if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'')
        {
            return Expand(raw[1..^1], defined);
        }

        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            return Expand(Unescape(raw[1..^1]), defined);
        }

        // 未加引号：行尾注释从「空格 + #」开始，值与注释之间的空格按约定丢弃。
        var comment = raw.IndexOf(" #", StringComparison.Ordinal);
        if (comment >= 0)
        {
            raw = raw[..comment].TrimEnd();
        }

        return Expand(raw, defined);
    }

    private static string Unescape(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 >= text.Length)
            {
                builder.Append(text[i]);
                continue;
            }

            i++;
            builder.Append(text[i] switch
            {
                'n' => '\n',
                't' => '\t',
                'r' => '\r',
                '"' => '"',
                '\\' => '\\',
                _ => text[i],
            });
        }

        return builder.ToString();
    }

    /// <summary>展开值中对同一文件内已定义键的 <c>${NAME}</c> 引用。</summary>
    private static string Expand(string text, Dictionary<string, string> defined)
    {
        if (!text.Contains("${", StringComparison.Ordinal))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var cursor = 0;

        while (cursor < text.Length)
        {
            var start = text.IndexOf("${", cursor, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, cursor, text.Length - cursor);
                break;
            }

            var end = text.IndexOf('}', start + 2);
            if (end < 0)
            {
                builder.Append(text, cursor, text.Length - cursor);
                break;
            }

            builder.Append(text, cursor, start - cursor);
            var name = text[(start + 2)..end];

            // 未定义时保持字面量：让上层（环境变量层）有机会接管，而不是静默变成空串。
            builder.Append(defined.TryGetValue(name, out var replacement) ? replacement : text[start..(end + 1)]);
            cursor = end + 1;
        }

        return builder.ToString();
    }
}
