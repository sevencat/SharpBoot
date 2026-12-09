using System.Collections.Concurrent;
using System.Reflection;

namespace SharpBoot.Expressions;

/// <summary>
/// 反射成员缓存：属性、字段与方法的查找结果按 (类型, 名字) 缓存。
/// </summary>
/// <remarks>
/// <para>
/// 表达式通常出现在会被反复求值的注解里，每次求值都做一次全成员扫描代价明显。
/// 缓存键包含参数个数：同名重载存在时，只有「名字 + 参数个数」才能确定候选集合。
/// </para>
/// <para>
/// 缓存的是 <see cref="MemberInfo"/> 与其访问委托，不缓存实例：同一表达式可以对不同对象求值。
/// </para>
/// </remarks>
internal static class ReflectionCache
{
    private static readonly ConcurrentDictionary<(Type Type, string Name), MemberInfo?> Members = new();

    private static readonly ConcurrentDictionary<(Type Type, string Name, int Arity), MethodInfo[]> Methods = new();

    /// <summary>查找可读的属性或字段，找不到返回 <see langword="null"/>。</summary>
    /// <param name="type">类型。</param>
    /// <param name="name">成员名。</param>
    /// <returns>成员。</returns>
    internal static MemberInfo? FindMember(Type type, string name)
        => Members.GetOrAdd((type, name), static key =>
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

            var property = key.Type.GetProperty(key.Name, flags);
            if (property is not null && property.CanRead && property.GetIndexParameters().Length == 0)
            {
                return property;
            }

            return key.Type.GetField(key.Name, flags);
        });

    /// <summary>查找同名且参数个数匹配的方法。</summary>
    /// <param name="type">类型。</param>
    /// <param name="name">方法名。</param>
    /// <param name="arity">参数个数。</param>
    /// <returns>候选方法；没有时为空数组。</returns>
    internal static MethodInfo[] FindMethods(Type type, string name, int arity)
        => Methods.GetOrAdd((type, name, arity), static key => key.Type
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.IgnoreCase)
            .Where(method => string.Equals(method.Name, key.Name, StringComparison.OrdinalIgnoreCase))
            .Where(method => method.GetParameters().Length == key.Arity)
            .Where(method => !method.IsGenericMethodDefinition)
            .ToArray());
}
