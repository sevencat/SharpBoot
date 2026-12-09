using System.Text;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Configuration;

/// <summary>
/// 基于 <see cref="IConfigurationView"/> 的配置值解析器，实现 <c>${key}</c> 与 <c>${key:default}</c>。
/// </summary>
/// <remarks>
/// <para>
/// 当前实现覆盖占位符与类型转换；表达式（<c>#{}</c>）、<c>[PropertySource]</c> 多源叠加、
/// <c>ConfigurationProperties</c> 绑定与 <c>EnvironmentVariableMode</c> 由 sharpboot-272972.7 补齐。
/// </para>
/// <para>
/// 解析顺序（docs/decisions.md §6.4）：递归替换 <c>${}</c> → 按目标类型转换。
/// 整串只含一个占位符时返回强类型值，与文本混排时按字符串拼接。
/// </para>
/// </remarks>
public sealed class PlaceholderPropertyResolver : IConfigurationValueResolver
{
    private readonly IConfigurationView _configuration;
    private readonly IConfigurationView _withFallback;
    private readonly IConfigurationView _withOverride;
    private readonly IReadOnlyList<string> _activeProfiles;

    /// <summary>创建实例。</summary>
    /// <param name="configuration">配置视图。</param>
    /// <param name="activeProfiles">已激活的 profile，用于 <c>${spring.profiles.active}</c> 之类的键。</param>
    /// <param name="environment">
    /// 环境变量层；为 <see langword="null"/> 时使用真实环境变量。
    /// 三种模式（Never/Fallback/Override）按 <c>[Value]</c> 上的声明各取所需。
    /// </param>
    public PlaceholderPropertyResolver(
        IConfigurationView configuration,
        IReadOnlyList<string>? activeProfiles = null,
        EnvironmentConfigurationView? environment = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        _activeProfiles = activeProfiles ?? [];

        var env = environment ?? new EnvironmentConfigurationView();
        _withFallback = EnvironmentConfigurationView.Wrap(configuration, EnvironmentVariableMode.Fallback, env);
        _withOverride = EnvironmentConfigurationView.Wrap(configuration, EnvironmentVariableMode.Override, env);
    }

    /// <summary>占位符前缀。</summary>
    public const string PlaceholderPrefix = "${";

    /// <summary>占位符后缀。</summary>
    public const string PlaceholderSuffix = "}";

    /// <summary>使用的配置视图。</summary>
    public IConfigurationView Configuration => _configuration;

    /// <inheritdoc />
    public object? Resolve(string text, Type targetType, string memberDescription)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(targetType);

        var resolved = ResolveText(text, memberDescription, []);
        if (resolved is null)
        {
            throw new InjectionException(
                $"{memberDescription} 无法解析配置 '{text}'：配置源中不存在对应键。");
        }

        return ConfigurationValueConverter.Convert(resolved, targetType, memberDescription, text);
    }

    /// <inheritdoc />
    public bool TryResolve(string text, Type targetType, out object? value)
    {
        try
        {
            value = Resolve(text, targetType, "表达式");
            return true;
        }
        catch (Exception ex) when (ex is InjectionException or FormatException or NotSupportedException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// 带环境变量模式解析配置文本。
    /// </summary>
    /// <param name="text">配置文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="mode">环境变量模式。</param>
    /// <param name="defaultValue">解析失败时使用的缺省值；为 <see langword="null"/> 表示无缺省值。</param>
    /// <param name="ignoreUnresolvable">解析失败时是否静默返回 <see langword="null"/>。</param>
    /// <returns>解析结果。</returns>
    /// <exception cref="InjectionException">无法解析且未声明忽略。</exception>
    /// <remarks>
    /// 这是 <c>[Value]</c> 注入的实际入口：缺省值优先级为「配置值 &gt; 环境变量（按模式） &gt; DefaultValue &gt; 抛异常或 null」。
    /// </remarks>
    public object? Resolve(
        string text,
        Type targetType,
        string memberDescription,
        EnvironmentVariableMode mode,
        object? defaultValue = null,
        bool ignoreUnresolvable = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(targetType);

        var view = mode switch
        {
            EnvironmentVariableMode.Never => _configuration,
            EnvironmentVariableMode.Override => _withOverride,
            _ => _withFallback,
        };

        var resolved = ResolveText(text, view, memberDescription, []);
        if (resolved is null)
        {
            if (defaultValue is not null)
            {
                return defaultValue is IConvertible || defaultValue.GetType() == targetType
                    ? defaultValue
                    : ConfigurationValueConverter.Convert(
                        Convert.ToString(defaultValue, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                        targetType,
                        memberDescription);
            }

            if (!ignoreUnresolvable)
            {
                throw new InjectionException(
                    $"{memberDescription} 无法解析配置 '{text}'：配置源与环境中都不存在对应键。"
                    + "请在 [Value] 上设置 DefaultValue，或添加 IgnoreUnresolvablePlaceholders = true。");
            }

            return null;
        }

        return ConfigurationValueConverter.Convert(resolved, targetType, memberDescription, text);
    }

    /// <summary>
    /// 递归替换文本中的所有占位符。
    /// </summary>
    /// <param name="text">原始文本。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="visited">已访问的键，用于循环检测。</param>
    /// <returns>替换后的文本；存在无法解析的占位符时返回 <see langword="null"/>。</returns>
    internal string? ResolveText(string text, string memberDescription, HashSet<string> visited)
        => ResolveText(text, _configuration, memberDescription, visited);

    private string? ResolveText(
        string text,
        IConfigurationView view,
        string memberDescription,
        HashSet<string> visited)
    {
        var cursor = 0;
        var builder = new StringBuilder(text.Length);
        var replacedAny = false;

        while (true)
        {
            var start = text.IndexOf(PlaceholderPrefix, cursor, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, cursor, text.Length - cursor);
                break;
            }

            builder.Append(text, cursor, start - cursor);
            var end = text.IndexOf(PlaceholderSuffix, start + PlaceholderPrefix.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new InjectionException(
                    $"{memberDescription} 的配置 '{text}' 中占位符未闭合：缺少 '{PlaceholderSuffix}'。");
            }

            var inner = text[(start + PlaceholderPrefix.Length)..end];
            var (key, fallback) = SplitKeyAndDefault(inner);
            var value = Lookup(key, view, memberDescription, visited);

            if (value is null)
            {
                if (fallback is null)
                {
                    return null;
                }

                builder.Append(fallback);
            }
            else
            {
                builder.Append(value);
            }

            replacedAny = true;
            cursor = end + PlaceholderSuffix.Length;
        }

        return replacedAny || builder.Length > 0 ? builder.ToString() : text;
    }

    private static (string Key, string? Fallback) SplitKeyAndDefault(string inner)
    {
        var separator = inner.IndexOf(':', StringComparison.Ordinal);
        return separator < 0
            ? (inner, null)
            : (inner[..separator], inner[(separator + 1)..]);
    }

    private string? Lookup(
        string key,
        IConfigurationView view,
        string memberDescription,
        HashSet<string> visited)
    {
        if (!visited.Add(key))
        {
            throw new InjectionException(
                $"{memberDescription} 的配置出现循环引用：{string.Join(" -> ", visited)} -> {key}。");
        }

        var value = view.GetValue(key);
        if (value is null && key is "spring.profiles.active" or "spring:profiles:active")
        {
            value = string.Join(',', _activeProfiles);
        }

        if (value is null)
        {
            visited.Remove(key);
            return null;
        }

        var nested = value.Contains(PlaceholderPrefix, StringComparison.Ordinal)
            ? ResolveText(value, view, memberDescription, visited)
            : value;

        visited.Remove(key);
        return nested;
    }
}
