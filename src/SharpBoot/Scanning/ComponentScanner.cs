using System.Reflection;
using System.Runtime.CompilerServices;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;

namespace SharpBoot.Scanning;

/// <summary>
/// 组件扫描器：把程序集里的注解翻译成有序的 <see cref="ComponentDescriptor"/> 列表。
/// </summary>
/// <remarks>
/// 扫描依赖反射与程序集枚举，是框架的核心入口。
/// 本框架不承诺 NativeAOT/裁剪兼容（见 docs/decisions.md §10）。
/// </remarks>
public static class ComponentScanner
{
    /// <summary>执行扫描。</summary>
    /// <param name="options">扫描参数。</param>
    /// <returns>按注册顺序排列的组件描述与诊断。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> 为 <see langword="null"/>。</exception>
    public static ScanResult Scan(ScanOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var diagnostics = new List<SharpBootDiagnostic>();
        var (assemblies, namespacePrefixes) = ResolveScope(options);
        var builder = new DescriptorBuilder(options, diagnostics);
        var descriptors = new List<ComponentDescriptor>();
        var visitedImports = new HashSet<Type>();
        var configurationPropertyTypes = new List<Type>();
        var configurationPropertyNamespaces = new List<string>();
        var registrars = new List<PendingRegistrar>();

        foreach (var assembly in assemblies)
        {
            foreach (var type in SafeGetTypes(assembly, diagnostics))
            {
                if (!IsCandidate(type, namespacePrefixes))
                {
                    continue;
                }

                CollectConfigurationPropertiesDeclarations(
                    type,
                    configurationPropertyTypes,
                    configurationPropertyNamespaces);

                var component = ResolveComponent(type);
                var isAspect = type.GetCustomAttribute<AspectAttribute>(inherit: true) is not null;
                var imports = type.GetCustomAttributes<ImportAttribute>(inherit: true).ToArray();
                var bindable = type.GetCustomAttribute<ConfigurationPropertiesAttribute>(inherit: true);
                var isConfiguration = type.GetCustomAttribute<ConfigurationAttribute>(inherit: true) is not null;

                if (component is null && !isAspect && imports.Length == 0 && bindable is null)
                {
                    continue;
                }

                if (!IsProfileActive(type, options.ActiveProfiles))
                {
                    diagnostics.Add(new SharpBootDiagnostic
                    {
                        Level = SharpBootDiagnosticLevel.Information,
                        Code = DiagnosticCodes.ConditionNotMatched,
                        Message = $"{type.Name} 未命中 active profile，已跳过。",
                        Source = type,
                    });
                    continue;
                }

                var effective = component ?? new ComponentAttribute();
                if (bindable is not null)
                {
                    descriptors.Add(builder.BuildClass(
                        type,
                        effective,
                        RegistrationSource.ConfigurationProperties,
                        bindable.Prefix));
                }
                else
                {
                    descriptors.Add(builder.BuildClass(type, effective, RegistrationSource.Component));
                }

                if (isConfiguration)
                {
                    AppendBeanMethods(type, builder, descriptors);
                }

                AppendImports(type, imports, builder, descriptors, visitedImports, diagnostics, registrars);
            }
        }

        var ordered = descriptors
            .OrderBy(static d => d.Order)
            .ThenBy(static d => d.ImplementationType.Assembly.GetName().Name, StringComparer.Ordinal)
            .ThenBy(static d => d.ImplementationType.MetadataToken)
            .ToList();

        ReportDuplicateBeanNames(ordered, diagnostics);

        return new ScanResult
        {
            Components = ordered,
            Diagnostics = diagnostics,
            ConfigurationPropertyTypes = configurationPropertyTypes.Distinct().ToList(),
            ConfigurationPropertyNamespaces = configurationPropertyNamespaces.Distinct().ToList(),
            Registrars = registrars,
        };
    }

    /// <summary>
    /// 解析组件注解：先看直接标注，再看元注解（组合注解）并搬运别名值。
    /// </summary>
    private static ComponentAttribute? ResolveComponent(Type type)
    {
        var direct = type.GetCustomAttribute<ComponentAttribute>(inherit: true);
        if (direct is not null)
        {
            return direct;
        }

        foreach (var attribute in type.GetCustomAttributes<Attribute>(inherit: true))
        {
            var attributeType = attribute.GetType();
            var meta = attributeType.GetCustomAttribute<ComponentAttribute>(inherit: false);
            if (meta is null)
            {
                continue;
            }

            // 元注解自身的声明值作为基线，再用用户注解上的别名值覆盖。
            var merged = new ComponentAttribute();
            AnnotationMirror.CopySameName(meta, merged);
            AnnotationMirror.CopyAliased(attribute, merged);
            return merged;
        }

        return null;
    }

    private static void CollectConfigurationPropertiesDeclarations(
        Type type,
        List<Type> types,
        List<string> namespaces)
    {
        foreach (var enable in type.GetCustomAttributes<EnableConfigurationPropertiesAttribute>(inherit: true))
        {
            types.AddRange(enable.Types);
        }

        foreach (var scan in type.GetCustomAttributes<ConfigurationPropertiesScanAttribute>(inherit: true))
        {
            namespaces.AddRange(scan.BasePackages);
        }
    }

    private static (IReadOnlyList<Assembly> Assemblies, IReadOnlyList<string> NamespacePrefixes) ResolveScope(
        ScanOptions options)
    {
        var assemblies = new List<Assembly>(options.Assemblies);
        var prefixes = new List<string>(options.NamespacePrefixes);

        foreach (var root in options.RootTypes)
        {
            if (!assemblies.Contains(root.Assembly))
            {
                assemblies.Add(root.Assembly);
            }

            foreach (var scan in root.GetCustomAttributes<ComponentScanAttribute>(inherit: true))
            {
                foreach (var marker in scan.MarkerTypes)
                {
                    if (!assemblies.Contains(marker.Assembly))
                    {
                        assemblies.Add(marker.Assembly);
                    }

                    if (scan.IncludeReferencedAssemblies)
                    {
                        AppendReferencedAssemblies(marker.Assembly, assemblies);
                    }
                }

                if (scan.Namespaces is { Length: > 0 } namespaces)
                {
                    prefixes.AddRange(namespaces);
                }
            }
        }

        return (assemblies.Distinct().ToList(), prefixes.Distinct().ToList());
    }

    private static void AppendReferencedAssemblies(Assembly assembly, List<Assembly> sink)
    {
        var loaded = AppDomain.CurrentDomain.GetAssemblies();
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            var candidate = loaded.FirstOrDefault(a => a.GetName().Name == reference.Name);
            if (candidate is not null && !sink.Contains(candidate))
            {
                sink.Add(candidate);
            }
        }
    }

    private static bool IsCandidate(Type type, IReadOnlyList<string> namespacePrefixes)
    {
        if (!type.IsClass || type.IsAbstract || type.IsValueType)
        {
            return false;
        }

        // 注解类本身不参与注册：它可能是组合注解的载体，但不是组件。
        if (typeof(Attribute).IsAssignableFrom(type))
        {
            return false;
        }

        if (type.IsNestedPrivate || type.IsNestedAssembly)
        {
            return false;
        }

        if (type.GetCustomAttribute<CompilerGeneratedAttribute>() is not null)
        {
            return false;
        }

        if (namespacePrefixes.Count == 0)
        {
            return true;
        }

        var ns = type.Namespace;
        if (ns is null)
        {
            return false;
        }

        foreach (var prefix in namespacePrefixes)
        {
            if (ns.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsProfileActive(Type type, IReadOnlyList<string> activeProfiles)
    {
        var profiles = type.GetCustomAttributes<ProfileAttribute>(inherit: true).ToArray();
        if (profiles.Length == 0)
        {
            return true;
        }

        return profiles.Any(profile => profile.Negate
            ? !profile.Profiles.Any(activeProfiles.Contains)
            : profile.Profiles.Any(activeProfiles.Contains));
    }

    private static void AppendBeanMethods(
        Type configurationType,
        DescriptorBuilder builder,
        List<ComponentDescriptor> sink)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var method in configurationType.GetMethods(flags))
        {
            if (method.GetCustomAttribute<BeanAttribute>(false) is null)
            {
                continue;
            }

            var descriptor = builder.BuildBeanMethod(configurationType, method);
            if (descriptor is not null)
            {
                sink.Add(descriptor);
            }
        }
    }

    private static void AppendImports(
        Type importingType,
        ImportAttribute[] imports,
        DescriptorBuilder builder,
        List<ComponentDescriptor> sink,
        HashSet<Type> visited,
        List<SharpBootDiagnostic> diagnostics,
        List<PendingRegistrar> registrars)
    {
        foreach (var import in imports)
        {
            foreach (var target in import.Types)
            {
                if (typeof(IImportSelector).IsAssignableFrom(target))
                {
                    var selector = (IImportSelector?)TryCreateInstance(target, diagnostics);
                    if (selector is null)
                    {
                        continue;
                    }

                    foreach (var selected in selector.SelectImports(importingType))
                    {
                        AppendImported(selected, builder, sink, visited, diagnostics);
                    }

                    continue;
                }

                if (typeof(IImportBeanDefinitionRegistrar).IsAssignableFrom(target))
                {
                    // 注册器需要真实上下文，扫描阶段只登记调用意图，由引擎执行。
                    registrars.Add(new PendingRegistrar(target, importingType));
                    continue;
                }

                AppendImported(target, builder, sink, visited, diagnostics);
            }
        }
    }

    private static void AppendImported(
        Type target,
        DescriptorBuilder builder,
        List<ComponentDescriptor> sink,
        HashSet<Type> visited,
        List<SharpBootDiagnostic> diagnostics)
    {
        if (!target.IsClass || target.IsAbstract)
        {
            diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.ImportTypeIgnored,
                Message = $"[Import] 指定的 {target.FullName} 不是可创建的具体类，已忽略。",
                Source = target,
            });
            return;
        }

        if (!visited.Add(target))
        {
            return;
        }

        var component = target.GetCustomAttribute<ComponentAttribute>(inherit: true)
            ?? ResolveComponent(target)
            ?? new ComponentAttribute();
        sink.Add(builder.BuildClass(target, component, RegistrationSource.Import));
    }

    private static object? TryCreateInstance(Type implementationType, List<SharpBootDiagnostic> diagnostics)
    {
        var constructor = implementationType.GetConstructor(Type.EmptyTypes);
        if (constructor is null)
        {
            diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.ImportSelectorInstantiationFailed,
                Message = $"{implementationType.FullName} 没有无参构造器，无法在注册阶段实例化。",
                Source = implementationType,
            });
            return null;
        }

        return constructor.Invoke(null);
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly, List<SharpBootDiagnostic> diagnostics)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.ImportTypeIgnored,
                Message = $"程序集 {assembly.GetName().Name} 部分类型加载失败，已跳过：{ex.Message}",
            });
            return ex.Types.OfType<Type>();
        }
    }

    private static void ReportDuplicateBeanNames(
        List<ComponentDescriptor> descriptors,
        List<SharpBootDiagnostic> diagnostics)
    {
        var seen = new Dictionary<string, Type>(StringComparer.Ordinal);

        foreach (var descriptor in descriptors)
        {
            var name = descriptor.DisplayName;
            if (!seen.TryAdd(name, descriptor.ImplementationType))
            {
                diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Warning,
                    Code = DiagnosticCodes.DuplicateBeanName,
                    Message = $"Bean 名称 {name} 重复：{seen[name].FullName} 与 "
                        + $"{descriptor.ImplementationType.FullName}，后者将覆盖前者。",
                    Source = descriptor.ImplementationType,
                });
            }
        }
    }
}
