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

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var logger = options.Logger;
        var diagnostics = new List<SharpBootDiagnostic>();
        var (assemblies, namespacePrefixes) = ResolveScope(options);
        var builder = new DescriptorBuilder(options, diagnostics);
        var descriptors = new List<ComponentDescriptor>();
        var visitedImports = new HashSet<Type>();
        var configurationPropertyTypes = new List<Type>();
        var configurationPropertyNamespaces = new List<string>();
        var registrars = new List<PendingRegistrar>();
        var skipped = new List<RegistrationEntry>();
        var assemblyInfos = new List<ScannedAssemblyInfo>();

        LogScanStart(logger, assemblies, namespacePrefixes, options.ActiveProfiles);

        foreach (var assembly in assemblies)
        {
            var typeCount = 0;
            var componentCount = 0;
            var assemblyAutoConfigurations = 0;

            foreach (var type in SafeGetTypes(assembly, diagnostics))
            {
                typeCount++;

                if (!IsCandidate(type, namespacePrefixes))
                {
                    if (logger.IsEnabled(SharpBootLogLevel.Trace))
                    {
                        logger.Log(SharpBootLogLevel.Trace, $"跳过 {type.FullName}：不满足类型或命名空间条件。");
                    }

                    continue;
                }

                // 自动配置只能经 SharpBoot.imports 注册；被扫描到就跳过，避免顺序竞争。
                var autoConfiguration = type.GetCustomAttribute<AutoConfigurationAttribute>(inherit: false);
                if (autoConfiguration is not null && !autoConfiguration.Scannable)
                {
                    diagnostics.Add(new SharpBootDiagnostic
                    {
                        Level = SharpBootDiagnosticLevel.Information,
                        Code = DiagnosticCodes.AutoConfigurationScanned,
                        Message = $"{type.Name} 标注了 [AutoConfiguration]，已跳过扫描；"
                            + "自动配置只能通过 SharpBoot.imports 清单注册。",
                        Source = type,
                    });
                    AddSkipped(skipped, type, "标注 [AutoConfiguration]，只能经清单注册");
                    logger.Log(SharpBootLogLevel.Debug, $"跳过 {type.Name}：自动配置只能经清单注册。");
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
                var isConfiguration = type.GetCustomAttribute<ConfigurationAttribute>(inherit: true) is not null
                    || autoConfiguration is not null;

                if (component is null && !isAspect && imports.Length == 0 && bindable is null && autoConfiguration is null)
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
                    AddSkipped(skipped, type, "未命中 active profile");
                    logger.Log(SharpBootLogLevel.Debug, $"跳过 {type.Name}：未命中 active profile。");
                    continue;
                }

                componentCount++;
                var effective = component ?? new ComponentAttribute();
                if (bindable is not null)
                {
                    descriptors.Add(builder.BuildClass(
                        type,
                        effective,
                        RegistrationSource.ConfigurationProperties,
                        bindable));
                }
                else
                {
                    descriptors.Add(builder.BuildClass(type, effective, RegistrationSource.Component));
                }

                if (isConfiguration)
                {
                    if (autoConfiguration is not null)
                    {
                        assemblyAutoConfigurations++;
                    }

                    AppendBeanMethods(type, builder, descriptors, logger);
                }

                AppendImports(type, imports, builder, descriptors, visitedImports, diagnostics, registrars, logger);
            }

            LogAssemblySummary(logger, assembly, typeCount, componentCount);
            assemblyInfos.Add(new ScannedAssemblyInfo
            {
                Name = assembly.GetName().Name ?? "<unknown>",
                TypeCount = typeCount,
                ComponentCount = componentCount,
                AutoConfigurationCount = assemblyAutoConfigurations,
            });
        }

        var ordered = descriptors
            .OrderBy(static d => d.Order)
            .ThenBy(static d => d.ImplementationType.Assembly.GetName().Name, StringComparer.Ordinal)
            .ThenBy(static d => d.ImplementationType.MetadataToken)
            .ToList();

        ReportDuplicateBeanNames(ordered, diagnostics);

        var autoConfigurations = AutoConfigurationSorter.Sort(
            CollectAutoConfigurations(assemblies, options, diagnostics, logger),
            diagnostics);

        if (logger.IsEnabled(SharpBootLogLevel.Debug))
        {
            LogRegistrationOrder(logger, ordered);
            foreach (var autoConfiguration in autoConfigurations)
            {
                logger.Log(SharpBootLogLevel.Debug, $"自动配置（按序）：{autoConfiguration.FullName}");
            }
        }

        timer.Stop();
        var report = options.CollectReport
            ? BuildReport(options, ordered, skipped, autoConfigurations, assemblyInfos, diagnostics, timer.Elapsed)
            : null;

        if (report is not null)
        {
            logger.Log(SharpBootLogLevel.Information, report.ToString());
            if (logger.IsEnabled(SharpBootLogLevel.Trace))
            {
                logger.Log(SharpBootLogLevel.Trace, report.ToText());
            }
        }
        else
        {
            logger.Log(
                SharpBootLogLevel.Information,
                $"扫描完成：程序集 {assemblies.Count} 个，注册 {ordered.Count} 个组件，"
                + $"自动配置 {autoConfigurations.Count} 个，跳过 {skipped.Count} 个，"
                + $"耗时 {timer.Elapsed.TotalMilliseconds:F1} ms。");
        }

        // [EnableConfigurationProperties] 显式列出的类型即使不在扫描范围内也要能绑定：
        // 把它们补成组件描述，行为和扫描到的绑定类一致。
        foreach (var explicitType in configurationPropertyTypes.Distinct())
        {
            if (ordered.Any(d => d.ImplementationType == explicitType
                && d.ConfigurationPrefix is not null))
            {
                continue;
            }

            var bindable = explicitType.GetCustomAttribute<ConfigurationPropertiesAttribute>(inherit: true);
            if (bindable is null)
            {
                diagnostics.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Warning,
                    Code = DiagnosticCodes.ConfigurationBindingFailed,
                    Message = $"[EnableConfigurationProperties] 列出的 {explicitType.Name} "
                        + "没有标注 [ConfigurationProperties]，已忽略。",
                    Source = explicitType,
                });
                continue;
            }

            ordered.Add(builder.BuildClass(
                explicitType,
                new ComponentAttribute(),
                RegistrationSource.ConfigurationProperties,
                bindable));
            logger.Log(
                SharpBootLogLevel.Debug,
                $"按 [EnableConfigurationProperties] 注册配置绑定 {explicitType.Name}（前缀 {bindable.Prefix}）。");
        }

        return new ScanResult
        {
            Components = ordered,
            AutoConfigurations = autoConfigurations,
            Diagnostics = diagnostics,
            ConfigurationPropertyTypes = configurationPropertyTypes.Distinct().ToList(),
            ConfigurationPropertyNamespaces = configurationPropertyNamespaces.Distinct().ToList(),
            Registrars = registrars,
            Report = report,
        };
    }

    /// <summary>
    /// 从扫描范围内的程序集读取自动配置清单，去掉被显式排除的类型。
    /// </summary>
    private static IReadOnlyList<Type> CollectAutoConfigurations(
        IReadOnlyList<Assembly> assemblies,
        ScanOptions options,
        List<SharpBootDiagnostic> diagnostics,
        ISharpBootLogger logger)
    {
        var result = new List<Type>();
        var seen = new HashSet<Type>();

        foreach (var assembly in assemblies)
        {
            var fromManifest = AutoConfigurationManifest.Read(assembly, diagnostics);
            if (fromManifest.Count > 0)
            {
                logger.Log(
                    SharpBootLogLevel.Debug,
                    $"程序集 {assembly.GetName().Name} 的 {AutoConfigurationManifest.ResourceName} "
                    + $"声明了 {fromManifest.Count} 个自动配置。");
            }

            foreach (var type in fromManifest)
            {
                if (IsExcludedAutoConfiguration(type, options))
                {
                    diagnostics.Add(new SharpBootDiagnostic
                    {
                        Level = SharpBootDiagnosticLevel.Information,
                        Code = DiagnosticCodes.ConditionNotMatched,
                        Message = $"{type.Name} 已在 ExcludedAutoConfigurations 中被排除。",
                        Source = type,
                    });
                    logger.Log(SharpBootLogLevel.Debug, $"排除自动配置 {type.Name}。");
                    continue;
                }

                if (seen.Add(type))
                {
                    result.Add(type);
                }
            }
        }

        return result;
    }

    private static bool IsExcludedAutoConfiguration(Type type, ScanOptions options)
    {
        if (options.ExcludedAutoConfigurations.Contains(type))
        {
            return true;
        }

        foreach (var name in options.ExcludedAutoConfigurationNames)
        {
            if (name == type.FullName || name == type.Name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 解析组件注解：先看直接标注，再看元注解（组合注解）并搬运别名值。
    /// </summary>
    private static ComponentAttribute? ResolveComponent(Type type)    {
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

    /// <summary>
    /// 把配置类上的 <c>[@Bean]</c> 方法展开成组件描述。
    /// </summary>
    /// <param name="configurationType">配置类。</param>
    /// <param name="builder">描述构建器。</param>
    /// <param name="sink">输出集合。</param>
    /// <param name="logger">日志输出。</param>
    internal static void AppendBeanMethods(
        Type configurationType,
        DescriptorBuilder builder,
        List<ComponentDescriptor> sink,
        ISharpBootLogger logger)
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
                if (logger.IsEnabled(SharpBootLogLevel.Trace))
                {
                    logger.Log(
                        SharpBootLogLevel.Trace,
                        $"{configurationType.Name}.{method.Name} 产出 Bean {descriptor.DisplayName}"
                        + $"（{descriptor.ImplementationType.Name}, {descriptor.Lifetime}）。");
                }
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
        List<PendingRegistrar> registrars,
        ISharpBootLogger logger)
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
                    logger.Log(
                        SharpBootLogLevel.Debug,
                        $"{importingType.Name} 导入注册器 {target.Name}，将在注册阶段执行。");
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

    private static void AddSkipped(List<RegistrationEntry> sink, Type type, string reason)
    {
        sink.Add(new RegistrationEntry
        {
            Type = type,
            DisplayName = type.Name,
            Decision = RegistrationDecision.Skipped,
            Reason = reason,
        });
    }

    private static void LogScanStart(
        ISharpBootLogger logger,
        IReadOnlyList<Assembly> assemblies,
        IReadOnlyList<string> namespacePrefixes,
        IReadOnlyList<string> activeProfiles)
    {
        if (!logger.IsEnabled(SharpBootLogLevel.Information))
        {
            return;
        }

        logger.Log(
            SharpBootLogLevel.Information,
            $"开始扫描：程序集 {assemblies.Count} 个"
            + $"，命名空间 {(namespacePrefixes.Count == 0 ? "<不限>" : string.Join(", ", namespacePrefixes))}"
            + $"，profile {(activeProfiles.Count == 0 ? "<无>" : string.Join(", ", activeProfiles))}。");
    }

    private static void LogAssemblySummary(
        ISharpBootLogger logger,
        Assembly assembly,
        int typeCount,
        int componentCount)
    {
        if (!logger.IsEnabled(SharpBootLogLevel.Debug))
        {
            return;
        }

        logger.Log(
            SharpBootLogLevel.Debug,
            $"程序集 {assembly.GetName().Name}：{typeCount} 个类型，{componentCount} 个组件。");
    }

    private static void LogRegistrationOrder(ISharpBootLogger logger, List<ComponentDescriptor> ordered)
    {
        for (var i = 0; i < ordered.Count; i++)
        {
            var descriptor = ordered[i];
            var services = descriptor.Services.Count == 0
                ? "<无服务>"
                : string.Join(", ", descriptor.Services.Select(static key => key.Name is null
                    ? key.ServiceType.Name
                    : $"{key.ServiceType.Name}#{key.Name}"));

            logger.Log(
                SharpBootLogLevel.Debug,
                $"注册 [{i}] {descriptor.DisplayName} -> {services} "
                + $"({descriptor.Lifetime}, {descriptor.InjectionPoints.Count} 注入点, 来源 {descriptor.Source})");

            if (!logger.IsEnabled(SharpBootLogLevel.Trace))
            {
                continue;
            }

            LogInjectionPoints(logger, descriptor);
        }
    }

    /// <summary>
    /// 输出单个组件的注入点明细。放在 Trace 是因为它随组件数量线性放大。
    /// </summary>
    private static void LogInjectionPoints(ISharpBootLogger logger, ComponentDescriptor descriptor)
    {
        foreach (var point in descriptor.InjectionPoints)
        {
            string detail;
            if (point.IsConfigurationValue)
            {
                detail = $"配置 '{point.ValueText}'";
            }
            else
            {
                detail = point.Qualifier is null
                    ? $"类型 {point.TargetType.Name}"
                    : $"类型 {point.TargetType.Name}（按名 {point.Qualifier}）";
            }

            logger.Log(
                SharpBootLogLevel.Trace,
                $"  {descriptor.DisplayName}.{point.Kind} {point.DisplayName}: {detail}"
                + $"{(point.Required ? string.Empty : "（可选）")}");
        }

        foreach (var autowired in descriptor.AutowiredMethods)
        {
            logger.Log(
                SharpBootLogLevel.Trace,
                $"  {descriptor.DisplayName} 注入方法 {autowired.Method.Name}"
                + $"（{autowired.Parameters.Count} 参数）");
        }

        if (descriptor.PostConstruct is not null)
        {
            logger.Log(
                SharpBootLogLevel.Trace,
                $"  {descriptor.DisplayName} 初始化回调 {descriptor.PostConstruct.Name}");
        }

        if (descriptor.PreDestroy is not null)
        {
            logger.Log(
                SharpBootLogLevel.Trace,
                $"  {descriptor.DisplayName} 销毁回调 {descriptor.PreDestroy.Name}");
        }
    }

    private static RegistrationReport BuildReport(
        ScanOptions options,
        List<ComponentDescriptor> ordered,
        List<RegistrationEntry> skipped,
        IReadOnlyList<Type> autoConfigurations,
        List<ScannedAssemblyInfo> assemblyInfos,
        List<SharpBootDiagnostic> diagnostics,
        TimeSpan elapsed)
    {
        var registered = new List<RegistrationEntry>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var descriptor = ordered[i];
            registered.Add(new RegistrationEntry
            {
                Type = descriptor.ImplementationType,
                DisplayName = descriptor.DisplayName,
                Decision = RegistrationDecision.Registered,
                Source = descriptor.Source,
                Services = descriptor.Services,
                Lifetime = descriptor.Lifetime,
                InjectionPointCount = descriptor.InjectionPoints.Count,
                Order = i,
                Reason = descriptor.FactoryMethod is not null
                    ? $"由 {descriptor.FactoryDeclaringType?.Name}.{descriptor.FactoryMethod.Name} 产出"
                    : null,
            });
        }

        return new RegistrationReport
        {
            Assemblies = assemblyInfos,
            NamespacePrefixes = options.NamespacePrefixes,
            ActiveProfiles = options.ActiveProfiles,
            Registered = registered,
            Skipped = skipped,
            AutoConfigurations = autoConfigurations
                .Select(static type => type.FullName ?? type.Name)
                .ToList(),
            ExcludedAutoConfigurations = [.. options.ExcludedAutoConfigurationNames],
            ScanDuration = elapsed,
            Diagnostics = diagnostics,
        };
    }
}
