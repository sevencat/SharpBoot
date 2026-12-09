using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 基于 <see cref="IConfiguration"/> 的配置值解析器，实现 <c>${key}</c> 与 <c>${key:default}</c>。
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
public sealed class PlaceholderPropertyResolver : IPropertyResolver
{
    private readonly IConfiguration _configuration;
    private readonly IReadOnlyList<string> _activeProfiles;

    /// <summary>创建实例。</summary>
    /// <param name="configuration">配置视图。</param>
    /// <param name="activeProfiles">已激活的 profile，用于 <c>${spring.profiles.active}</c> 之类的键。</param>
    public PlaceholderPropertyResolver(IConfiguration configuration, IReadOnlyList<string>? activeProfiles = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        _activeProfiles = activeProfiles ?? [];
    }

    /// <summary>占位符前缀。</summary>
    public const string PlaceholderPrefix = "${";

    /// <summary>占位符后缀。</summary>
    public const string PlaceholderSuffix = "}";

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

        return ConvertValue(resolved, targetType, memberDescription, text);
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
    /// 递归替换文本中的所有占位符。
    /// </summary>
    /// <param name="text">原始文本。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="visited">已访问的键，用于循环检测。</param>
    /// <returns>替换后的文本；存在无法解析的占位符时返回 <see langword="null"/>。</returns>
    internal string? ResolveText(string text, string memberDescription, HashSet<string> visited)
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
            var value = Lookup(key, memberDescription, visited);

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

    private string? Lookup(string key, string memberDescription, HashSet<string> visited)
    {
        if (!visited.Add(key))
        {
            throw new InjectionException(
                $"{memberDescription} 的配置出现循环引用：{string.Join(" -> ", visited)} -> {key}。");
        }

        var value = _configuration.GetSection(key).Value;
        if (value is null && key == "spring.profiles.active")
        {
            value = string.Join(',', _activeProfiles);
        }

        if (value is null)
        {
            visited.Remove(key);
            return null;
        }

        var nested = value.Contains(PlaceholderPrefix, StringComparison.Ordinal)
            ? ResolveText(value, memberDescription, visited)
            : value;

        visited.Remove(key);
        return nested;
    }

    /// <summary>
    /// 把文本转换为目标类型，支持基元、枚举、可空、数组、集合与 <see cref="TypeConverter"/> 兜底。
    /// </summary>
    /// <param name="text">已替换占位符的文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="original">原始配置文本。</param>
    /// <returns>转换后的值。</returns>
    public static object? ConvertValue(string text, Type targetType, string memberDescription, string original)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying == typeof(string))
        {
            return text;
        }

        if (string.IsNullOrEmpty(text))
        {
            if (underlying.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
            {
                throw new InjectionException(
                    $"{memberDescription} 的配置 '{original}' 为空，无法转换为 {targetType.Name}。");
            }

            return null;
        }

        try
        {
            if (underlying == typeof(bool))
            {
                return bool.Parse(text);
            }

            if (underlying == typeof(char) && text.Length == 1)
            {
                return text[0];
            }

            if (underlying.IsEnum)
            {
                return Enum.Parse(underlying, text, ignoreCase: true);
            }

            if (underlying == typeof(TimeSpan))
            {
                return TimeSpan.Parse(text, CultureInfo.InvariantCulture);
            }

            if (underlying == typeof(DateTime))
            {
                return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            }

            if (underlying == typeof(DateTimeOffset))
            {
                return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            }

            if (underlying == typeof(Guid))
            {
                return Guid.Parse(text);
            }

            if (underlying.IsPrimitive || underlying == typeof(decimal))
            {
                return Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture);
            }

            if (underlying.IsArray || (underlying.IsGenericType
                && underlying.GetGenericTypeDefinition() == typeof(List<>)))
            {
                return ConvertCollection(text, underlying, memberDescription, original);
            }

            var converter = TypeDescriptor.GetConverter(underlying);
            if (converter.CanConvertFrom(typeof(string)))
            {
                return converter.ConvertFromInvariantString(text);
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException
            or ArgumentException)
        {
            throw new InjectionException(
                $"{memberDescription} 的配置 '{original}' 无法转换为 {targetType.Name}：{ex.Message}", ex);
        }

        throw new InjectionException(
            $"{memberDescription} 的目标类型 {targetType.Name} 不支持从字符串转换（配置 '{original}'）。");
    }

    /// <summary>
    /// 转换数组或 <see cref="List{T}"/>，按逗号拆分后逐项转换。
    /// </summary>
    /// <param name="text">已替换占位符的文本。</param>
    /// <param name="underlying">目标类型（数组或 <see cref="List{T}"/>）。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="original">原始配置文本。</param>
    /// <returns>转换后的集合。</returns>
    private static object? ConvertCollection(string text, Type underlying, string memberDescription, string original)
    {
        var elementType = underlying.IsArray
            ? underlying.GetElementType()!
            : underlying.GetGenericArguments()[0];

        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (underlying.IsArray)
        {
            var array = Array.CreateInstance(elementType, parts.Length);
            for (var i = 0; i < parts.Length; i++)
            {
                array.SetValue(ConvertValue(parts[i], elementType, memberDescription, original), i);
            }

            return array;
        }

        var listType = typeof(List<>).MakeGenericType(elementType);
        var list = (IList)Activator.CreateInstance(listType)!;
        foreach (var part in parts)
        {
            list.Add(ConvertValue(part, elementType, memberDescription, original));
        }

        return list;
    }
}
