using System.Reflection;
using SharpBoot.Attributes;

namespace SharpBoot.Metadata;

/// <summary>
/// 组合注解的属性搬运：把元注解与别名的值合并到一个注解实例上。
/// </summary>
/// <remarks>
/// 反射实现，仅由扫描器使用。本框架不承诺 NativeAOT/裁剪兼容，见 docs/decisions.md §10。
/// </remarks>
internal static class AnnotationMirror
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;

    /// <summary>按同名属性把 <paramref name="source"/> 的值复制到 <paramref name="target"/>。</summary>
    /// <param name="source">来源实例。</param>
    /// <param name="target">目标实例。</param>
    internal static void CopySameName(object source, object target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var sourceType = source.GetType();
        var targetType = target.GetType();

        foreach (var targetProperty in targetType.GetProperties(Flags))
        {
            if (!targetProperty.CanWrite)
            {
                continue;
            }

            var sourceProperty = sourceType.GetProperty(targetProperty.Name, Flags);
            if (sourceProperty is null || !sourceProperty.CanRead)
            {
                continue;
            }

            var value = sourceProperty.GetValue(source);
            if (value is not null)
            {
                TryAssign(targetProperty, target, value);
            }
        }
    }

    /// <summary>按 <see cref="AliasForAttribute"/> 把 <paramref name="source"/> 的属性映射到 <paramref name="target"/>。</summary>
    /// <param name="source">用户的注解实例。</param>
    /// <param name="target">元注解实例。</param>
    internal static void CopyAliased(object source, object target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var sourceType = source.GetType();
        var targetType = target.GetType();

        foreach (var sourceProperty in sourceType.GetProperties(Flags))
        {
            if (!sourceProperty.CanRead)
            {
                continue;
            }

            var alias = sourceProperty.GetCustomAttribute<AliasForAttribute>(inherit: true);
            if (alias is null)
            {
                continue;
            }

            if (alias.Annotation is not null && !alias.Annotation.IsAssignableFrom(targetType))
            {
                continue;
            }

            var targetProperty = targetType.GetProperty(alias.Attribute, Flags);
            if (targetProperty is null || !targetProperty.CanWrite)
            {
                continue;
            }

            var value = sourceProperty.GetValue(source);
            if (value is null)
            {
                if (alias.DefaultValue is not null)
                {
                    TryAssign(targetProperty, target, alias.DefaultValue);
                }

                continue;
            }

            TryAssign(targetProperty, target, value);
        }
    }

    private static void TryAssign(PropertyInfo targetProperty, object target, object value)
    {
        var targetType = targetProperty.PropertyType;
        var valueType = value.GetType();

        if (targetType.IsInstanceOfType(value))
        {
            targetProperty.SetValue(target, value);
            return;
        }

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying.IsEnum)
        {
            var text = value as string ?? value.ToString();
            if (text is not null && Enum.TryParse(underlying, text, ignoreCase: true, out var parsed))
            {
                targetProperty.SetValue(target, parsed);
            }

            return;
        }

        if (underlying == typeof(string))
        {
            targetProperty.SetValue(target, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        if (valueType.IsPrimitive && underlying.IsPrimitive)
        {
            try
            {
                targetProperty.SetValue(target, Convert.ChangeType(value, underlying, System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (InvalidCastException)
            {
                // 无法安全转换时保留目标原值。
            }
            catch (FormatException)
            {
                // 同上。
            }
        }
    }
}
