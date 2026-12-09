using System.Reflection;

namespace SharpBoot.Expressions;

/// <summary>
/// 类型解析：把表达式里的类型名映射为 <see cref="Type"/>。
/// </summary>
/// <remarks>
/// <para>
/// 支持三种写法，按顺序尝试：完整类型名（<c>System.DateTime</c>）、
/// 已加载程序集内的短名（<c>Guid</c>）、以及指定程序集名（<c>T(Foo, MyAssembly)</c>）。
/// </para>
/// <para>
/// 这里只管「能不能找到」，不管「允不允许使用」——安全策略（白名单、拒绝静态调用）
/// 由上层在调用前用 <see cref="Resolver"/> 的组合决定，见 docs/decisions.md §6.3。
/// </para>
/// </remarks>
public static class TypeResolver
{
    private static readonly string[] WellKnownNamespaces =
    [
        "System",
        "System.Collections.Generic",
        "System.Text",
        "System.Linq",
    ];

    /// <summary>可替换的解析委托；为 <see langword="null"/> 时使用默认实现。</summary>
    /// <remarks>安全策略或测试可以在这里注入自己的解析逻辑。</remarks>
    public static Func<string, string?, Type?>? Resolver { get; set; }

    /// <summary>解析类型名。</summary>
    /// <param name="typeName">类型名，可含命名空间。</param>
    /// <param name="assemblyName">可选程序集名。</param>
    /// <returns>类型；找不到时返回 <see langword="null"/>。</returns>
    public static Type? Resolve(string typeName, string? assemblyName = null)
    {
        ArgumentNullException.ThrowIfNull(typeName);

        if (Resolver is not null)
        {
            return Resolver(typeName, assemblyName);
        }

        if (assemblyName is not null)
        {
            var explicitType = ResolveFrom(assemblyName, typeName);
            if (explicitType is not null)
            {
                return explicitType;
            }
        }

        // 完整名：Type.GetType 能处理程序集限定的写法。
        var direct = Type.GetType(typeName, throwOnError: false);
        if (direct is not null)
        {
            return direct;
        }

        // 已加载程序集里按完整名找。
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(typeName, throwOnError: false);
            if (type is not null)
            {
                return type;
            }
        }

        // 短名：在常用命名空间里拼一次，覆盖 `Guid`、`DateTime` 这类写法。
        if (!typeName.Contains('.', StringComparison.Ordinal))
        {
            foreach (var ns in WellKnownNamespaces)
            {
                var candidate = Type.GetType($"{ns}.{typeName}", throwOnError: false);
                if (candidate is not null)
                {
                    return candidate;
                }
            }

            // 最后在已加载程序集里按短名扫一遍。
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.OfType<Type>().ToArray();
                }

                var match = types.FirstOrDefault(
                    type => string.Equals(type.Name, typeName, StringComparison.Ordinal));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }

    private static Type? ResolveFrom(string assemblyName, string typeName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return assembly.GetType(typeName, throwOnError: false);
        }

        return null;
    }
}
