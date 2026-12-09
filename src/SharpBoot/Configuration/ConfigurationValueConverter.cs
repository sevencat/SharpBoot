using System.Collections;
using System.ComponentModel;
using System.Globalization;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 配置文本到强类型的转换。占位符解析与强类型绑定共用这一份规则。
/// </summary>
/// <remarks>
/// 支持：基元、<see cref="decimal"/>、<see cref="string"/>、<see cref="char"/>、枚举、
/// <see cref="Guid"/>、<see cref="TimeSpan"/>、<see cref="DateTime"/>、<see cref="DateTimeOffset"/>、
/// 可空类型、数组与 <see cref="List{T}"/>（逗号分隔），其余类型交给 <see cref="TypeDescriptor"/> 兜底。
/// </remarks>
public static class ConfigurationValueConverter
{
    /// <summary>
    /// 判断目标类型能否直接由一段文本（逗号分隔集合、标量）构造出来。
    /// </summary>
    /// <param name="targetType">目标类型。</param>
    /// <returns>能从文本构造返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// <para>
    /// 供 <c>[Value]</c> 决定走哪条路径：能由文本构造的直接转换；
    /// 不能的（实体、含实体的集合、字典）改用 <see cref="ConfigurationBinder"/> 按配置节绑定。
    /// </para>
    /// <para>
    /// 集合按元素类型递归判断：<c>List&lt;int&gt;</c> 为 <see langword="true"/>，
    /// <c>List&lt;Endpoint&gt;</c> 为 <see langword="false"/>。
    /// </para>
    /// </remarks>
    public static bool CanConvertFromString(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying == typeof(string))
        {
            return true;
        }

        if (underlying.IsPrimitive
            || underlying.IsEnum
            || underlying == typeof(decimal)
            || underlying == typeof(char)
            || underlying == typeof(Guid)
            || underlying == typeof(TimeSpan)
            || underlying == typeof(DateTime)
            || underlying == typeof(DateTimeOffset))
        {
            return true;
        }

        if (TryGetCollectionElementType(underlying, out var elementType))
        {
            return CanConvertFromString(elementType);
        }

        return TypeDescriptor.GetConverter(underlying).CanConvertFrom(typeof(string));
    }

    /// <summary>把配置文本转换为目标类型。</summary>
    /// <param name="text">已解析的配置文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="description">出错时用于定位的键或成员描述。</param>
    /// <param name="sourceText">
    /// 原始配置文本（例如 <c>${app.port}</c>），仅用于错误消息，便于用户看到是哪个键出的问题。
    /// 为 <see langword="null"/> 时使用 <paramref name="text"/>。
    /// </param>
    /// <returns>转换后的值。</returns>
    /// <exception cref="InjectionException">无法转换。</exception>
    public static object? Convert(string text, Type targetType, string description, string? sourceText = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(targetType);

        var origin = sourceText ?? text;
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
                    $"{description} 的配置 '{origin}' 为空，无法转换为 {targetType.Name}。");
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
                return System.Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture);
            }

            if (underlying.IsArray || TryGetCollectionElementType(underlying, out _))
            {
                return ConvertCollection(text, underlying, description, origin);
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
                $"{description} 的配置 '{origin}' 无法转换为 {targetType.Name}：{ex.Message}", ex);
        }

        throw new InjectionException(
            $"{description} 的目标类型 {targetType.Name} 不支持从字符串转换（配置 '{origin}'）。");
    }

    private static object ConvertCollection(string text, Type underlying, string description, string origin)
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
                array.SetValue(Convert(parts[i], elementType, description, origin), i);
            }

            return array;
        }

        // 统一返回 List<T>：它同时满足 IList<T>、IReadOnlyList<T>、ICollection<T> 与 IEnumerable<T>，
        // 因此目标声明成接口时也能直接赋值，不必为每种接口各造一个实现。
        var listType = typeof(List<>).MakeGenericType(elementType);
        var list = (IList)Activator.CreateInstance(listType)!;
        foreach (var part in parts)
        {
            list.Add(Convert(part, elementType, description, origin));
        }

        return list;
    }

    /// <summary>
    /// 判断是否为「可由逗号文本构造」的集合形态，并取出元素类型。
    /// </summary>
    /// <param name="type">目标类型。</param>
    /// <param name="elementType">元素类型。</param>
    /// <returns>是受支持的集合返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 覆盖数组与 <c>List&lt;T&gt;</c>/<c>IList&lt;T&gt;</c>/<c>ICollection&lt;T&gt;</c>/
    /// <c>IEnumerable&lt;T&gt;</c>/<c>IReadOnlyList&lt;T&gt;</c>/<c>IReadOnlyCollection&lt;T&gt;</c>。
    /// 字典不在此列：它由 <see cref="ConfigurationBinder"/> 按配置节绑定。
    /// </remarks>
    internal static bool TryGetCollectionElementType(Type type, out Type elementType)
    {
        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(List<>)
                || definition == typeof(IList<>)
                || definition == typeof(ICollection<>)
                || definition == typeof(IEnumerable<>)
                || definition == typeof(IReadOnlyList<>)
                || definition == typeof(IReadOnlyCollection<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }
        }

        elementType = null!;
        return false;
    }
}
