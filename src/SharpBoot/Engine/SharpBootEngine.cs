using System.Diagnostics.CodeAnalysis;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Metadata;
using SharpBoot.Scanning;

namespace SharpBoot.Engine;

/// <summary>
/// 两阶段注册引擎：先注册用户侧组件，再注册自动配置。
/// </summary>
/// <remarks>
/// <para>
/// 阶段划分是自动配置能工作的前提（docs/decisions.md §4.8）：
/// </para>
/// <list type="number">
/// <item><b>阶段一</b>：扫描到的组件、<c>@Configuration</c> 的 <c>@Bean</c>、<c>@Import</c> 引入的类型、
/// 模块登记项。条件在此阶段按顺序即时求值。</item>
/// <item><b>阶段二</b>：<c>SharpBoot.imports</c> 里已排序的自动配置类。因为阶段一已全部完成，
/// 其中的 <c>[ConditionalOnMissingBean]</c> 能看到用户定义，实现「默认实现 + 用户覆盖」。</item>
/// </list>
/// <para>
/// 每个注册在交给后端前求值条件；不满足即跳过并记诊断，
/// 这样「为什么这个 Bean 没注册」在日志里能直接看到原因。
/// </para>
/// </remarks>
public static class SharpBootEngine
{
    /// <summary>执行两阶段注册并构建容器。</summary>
    /// <param name="options">启动选项。</param>
    /// <returns>启动结果。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> 为 <see langword="null"/>。</exception>
    [RequiresUnreferencedCode("扫描与反射装配依赖完整元数据；本框架不承诺裁剪兼容。")]
    public static SharpBootApplication Start(SharpBootOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var logger = options.Logger;
        var diagnostics = new List<SharpBootDiagnostic>();
        var collector = new DiagnosticCollector(diagnostics, options.Diagnostics);

        var scanOptions = WithLogger(options.Scan, logger);
        logger.Log(
            SharpBootLogLevel.Debug,
            $"扫描范围：程序集 {scanOptions.Assemblies.Count} 个"
            + $"（{string.Join(", ", scanOptions.Assemblies.Select(static a => a.GetName().Name))}），"
            + $"命名空间 {(scanOptions.NamespacePrefixes.Count == 0 ? "<不限>" : string.Join(", ", scanOptions.NamespacePrefixes))}，"
            + $"profile {(scanOptions.ActiveProfiles.Count == 0 ? "<无>" : string.Join(", ", scanOptions.ActiveProfiles))}");

        var scanTimer = System.Diagnostics.Stopwatch.StartNew();
        var scanResult = ComponentScanner.Scan(scanOptions);
        scanTimer.Stop();
        diagnostics.AddRange(scanResult.Diagnostics);

        logger.Log(
            SharpBootLogLevel.Information,
            $"扫描完成：{scanResult.Components.Count} 个组件，"
            + $"{scanResult.AutoConfigurations.Count} 个自动配置，"
            + $"{scanResult.Diagnostics.Count} 条扫描诊断，耗时 {scanTimer.ElapsedMilliseconds} ms");

        // 表达式引擎必须一并交给占位符解析器，否则 [Value("...")] 里的 #{} 无法求值：
        // 只设置 options.Expressions 而不传这里，UseExpressions 对 [Value] 等于没生效。
        var propertyResolver = options.PropertyResolver
            ?? new PlaceholderPropertyResolver(
                options.Configuration,
                scanOptions.ActiveProfiles,
                expressions: options.Expressions);

        // 切面在注册阶段之前确定：注册与激活都要按它决定是否织入。
        var aspects = scanResult.Components
            .Select(static descriptor => descriptor.Aspect)
            .Where(static aspect => aspect is not null)
            .Select(static aspect => aspect!)
            .ToList();
        var weaver = new Aop.AspectWeaver(aspects, options.ProxyFactory, collector);

        var activator = new DefaultBeanActivator(propertyResolver, options.Configuration, collector)
        {
            Logger = logger,
            Aspects = weaver,
        };
        var backend = options.BackendFactory(activator);

        logger.Log(
            SharpBootLogLevel.Information,
            aspects.Count == 0
                ? "未发现切面，AOP 关闭"
                : $"发现 {aspects.Count} 个切面（{string.Join(", ", aspects.Select(static a => a.AspectType.Name))}）");

        logger.Log(SharpBootLogLevel.Information, $"容器后端 {backend.Name}：阶段一开始");

        var registration = new RegistrationContext(backend);
        var beanNames = new List<string>();
        var engineSkipped = new List<RegistrationEntry>();

        var conditionContext = new ConditionContext(
            backend,
            options.Configuration,
            scanOptions.ActiveProfiles,
            scanOptions.Assemblies,
            options.Expressions,
            collector);

        // 阶段一 A：模块可以先登记组件，让后续用户组件的条件能看到它们。
        RunModules(options.Modules, registration, logger);
        Flush(registration, backend, logger);

        // 阶段一 B：用户侧组件。
        foreach (var descriptor in scanResult.Components)
        {
            TryRegister(
                descriptor, backend, conditionContext, collector, logger, beanNames, engineSkipped);
        }

        // 阶段一 C：扫描期记录的导入注册器。
        RunRegistrars(scanResult.Registrars, registration, logger);
        Flush(registration, backend, logger);

        // 阶段二：自动配置。
        if (scanResult.AutoConfigurations.Count > 0)
        {
            logger.Log(
                SharpBootLogLevel.Information,
                $"阶段二开始：{scanResult.AutoConfigurations.Count} 个自动配置，"
                + $"阶段一已注册 {beanNames.Count} 个 Bean");
        }

        RegisterAutoConfigurations(
            scanResult.AutoConfigurations,
            scanOptions,
            backend,
            conditionContext,
            collector,
            logger,
            beanNames,
            engineSkipped);

        // 现成实例最后登记：它们应当覆盖同名的组件注册。
        if (options.RegisterInstances)
        {
            foreach (var (instance, services) in registration.PendingInstances)
            {
                backend.Register(new BeanRegistration
                {
                    ImplementationType = instance.GetType(),
                    Services = services,
                    Lifetime = BeanLifetime.Singleton,
                    Factory = _ => instance,
                    DiagnosticName = instance.GetType().Name,
                });
                beanNames.Add(instance.GetType().Name);
            }
        }

        var buildTimer = System.Diagnostics.Stopwatch.StartNew();
        IContainer container = backend.Build();
        buildTimer.Stop();
        logger.Log(
            SharpBootLogLevel.Debug,
            $"容器构建完成（{backend.Name}），耗时 {buildTimer.ElapsedMilliseconds} ms，已登记 {beanNames.Count} 个 Bean");

        // 织入器要拿到容器才能解析切面实例；装饰后的视图让「应用层直接 Resolve」也经过代理。
        weaver.UseContainer(container);
        if (weaver.IsEnabled)
        {
            container = new Aop.AopContainerView(container, weaver);
        }

        // 最外层短路 IContainer / IServiceScope：让应用层 Resolve 也能拿到容器自身。
        // 注入路径由激活器直接处理，两处返回同一份视图，见 SelfResolvingContainerView。
        container = new SelfResolvingContainerView(container);

        // 后置处理器本身要从容器解析，因此只能在 Build 之后装配给激活器。
        var processors = container.ResolveAll<IBeanPostProcessor>();
        if (processors.Count > 0)
        {
            activator.UseLifecycle(new LifecycleInvoker(processors, logger, collector));
            logger.Log(SharpBootLogLevel.Debug, $"启用 {processors.Count} 个 BeanPostProcessor");
        }

        // 单例默认 eager：容器构建完成后立即实例化，让配置错误在启动期暴露。
        var eagerTimer = System.Diagnostics.Stopwatch.StartNew();
        var instantiated = InstantiateEagerSingletons(
            container, beanNames, scanResult, activator, logger, collector);
        eagerTimer.Stop();
        logger.Log(
            SharpBootLogLevel.Debug,
            $"单例预实例化 {instantiated} 个，耗时 {eagerTimer.ElapsedMilliseconds} ms");

        RunStartables(container, logger, collector);

        var report = scanResult.Report is null
            ? null
            : WithBackend(scanResult.Report, backend.Name, engineSkipped);

        var application = new SharpBootApplication(
            container, diagnostics, report, beanNames, activator.Shutdown);

        logger.Log(
            SharpBootLogLevel.Information,
            $"启动完成：注册 {beanNames.Count} 个 Bean，其中 eager 实例化 {instantiated} 个，"
            + $"自动配置 {scanResult.AutoConfigurations.Count} 个，"
            + $"诊断 {diagnostics.Count} 条"
            + $"（错误 {diagnostics.Count(static d => d.Level == SharpBootDiagnosticLevel.Error)} 条）。");

        return application;
    }

    /// <summary>
    /// 预实例化所有非延迟单例。
    /// </summary>
    /// <param name="container">容器。</param>
    /// <param name="beanNames">已注册的名称列表，用于跳过延迟项。</param>
    /// <param name="scanResult">扫描结果，用于取得延迟标记。</param>
    /// <param name="activator">激活器。</param>
    /// <param name="logger">日志。</param>
    /// <param name="collector">诊断。</param>
    /// <returns>实际实例化的数量。</returns>
    /// <remarks>
    /// 单个实例化失败只记诊断并继续：一个 Bean 坏掉不应该让整个应用的诊断信息全部丢失，
    /// 而且失败原因已经由诊断携带。
    /// </remarks>
    private static int InstantiateEagerSingletons(
        IContainer container,
        IReadOnlyList<string> beanNames,
        ScanResult scanResult,
        DefaultBeanActivator activator,
        ISharpBootLogger logger,
        ISharpBootDiagnostics collector)
    {
        var lazyTypes = new HashSet<Type>(
            scanResult.Components.Where(static d => d.IsLazy).Select(static d => d.ImplementationType));

        var count = 0;
        foreach (var descriptor in scanResult.Components)
        {
            if (descriptor.IsLazy
                || descriptor.Lifetime != BeanLifetime.Singleton
                || descriptor.IsOpenGeneric
                || descriptor.FactoryDeclaringType is not null && lazyTypes.Contains(descriptor.FactoryDeclaringType))
            {
                continue;
            }

            // 优先按实现类型解析，取不到再按第一个无名服务键解析。
            var key = descriptor.Services.FirstOrDefault(static s => s.Name is null);
            if (key.ServiceType is null)
            {
                continue;
            }

            // 条件装配跳过的组件仍留在 scanResult 里，不能拿来预实例化：
            // 否则会产生一条「预实例化失败」的错误诊断，掩盖真正的配置问题。
            if (!container.IsRegistered(key))
            {
                continue;
            }

            try
            {
                _ = container.Resolve(key);
                count++;
            }
            catch (Exception ex)
            {
                collector.Write(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.EagerInstantiationFailed,
                    Message = $"{descriptor.DisplayName} 预实例化失败：{ex.Message}",
                    Source = descriptor.ImplementationType,
                });
                logger.Log(
                    SharpBootLogLevel.Error,
                    $"{descriptor.DisplayName} 预实例化失败：{ex.Message}",
                    ex);
            }
        }

        if (count > 0)
        {
            logger.Log(SharpBootLogLevel.Information, $"已预实例化 {count} 个单例");
        }

        _ = beanNames;
        _ = activator;
        return count;
    }

    /// <summary>
    /// 执行 <see cref="IOrderedStartable"/>，按 <see cref="IOrderedStartable.Index"/> 升序。
    /// </summary>
    /// <param name="container">容器。</param>
    /// <param name="logger">日志。</param>
    /// <param name="collector">诊断。</param>
    private static void RunStartables(
        IContainer container,
        ISharpBootLogger logger,
        ISharpBootDiagnostics collector)
    {
        var startables = container.ResolveAll<IOrderedStartable>();
        if (startables.Count == 0)
        {
            return;
        }

        foreach (var startable in startables.OrderBy(static s => s.Index).ThenBy(static s => s.GetType().FullName))
        {
            try
            {
                logger.Log(SharpBootLogLevel.Debug, $"执行启动钩子 {startable.GetType().Name}（Index {startable.Index}）");
                startable.Start();
            }
            catch (Exception ex)
            {
                collector.Write(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.LifecycleCallbackFailed,
                    Message = $"启动钩子 {startable.GetType().Name} 抛出异常：{ex.Message}",
                    Source = startable.GetType(),
                });
            }
        }
    }

    private static void RegisterAutoConfigurations(
        IReadOnlyList<Type> autoConfigurations,
        ScanOptions scanOptions,
        IContainerBackend backend,
        ConditionContext conditionContext,
        ISharpBootDiagnostics collector,
        ISharpBootLogger logger,
        List<string> beanNames,
        List<RegistrationEntry> skipped)
    {
        var builder = new DescriptorBuilder(scanOptions, []);

        foreach (var type in autoConfigurations)
        {
            if (!IsProfileActive(type, conditionContext.ActiveProfiles))
            {
                RecordSkip(skipped, type, "未命中 active profile", collector, logger);
                continue;
            }

            var failing = type
                .GetCustomAttributes(typeof(ConditionalAttribute), inherit: true)
                .Cast<ConditionalAttribute>()
                .FirstOrDefault(condition => !condition.Matches(conditionContext));

            if (failing is not null)
            {
                RecordSkip(skipped, type, $"条件不满足：{failing.GetType().Name}", collector, logger);
                continue;
            }

            var descriptors = new List<ComponentDescriptor>
            {
                builder.BuildClass(
                    type,
                    new ComponentAttribute(),
                    RegistrationSource.AutoConfiguration),
            };

            ComponentScanner.AppendBeanMethods(type, builder, descriptors, logger);

            foreach (var descriptor in descriptors)
            {
                TryRegister(
                    descriptor, backend, conditionContext, collector, logger, beanNames, skipped);
            }

            logger.Log(SharpBootLogLevel.Debug, $"自动配置已处理：{type.Name}");
        }
    }

    private static void TryRegister(
        ComponentDescriptor descriptor,
        IContainerBackend backend,
        ConditionContext conditionContext,
        ISharpBootDiagnostics collector,
        ISharpBootLogger logger,
        List<string> beanNames,
        List<RegistrationEntry> skipped)
    {
        if (!IsProfileActive(descriptor, conditionContext.ActiveProfiles))
        {
            RecordSkip(skipped, descriptor.ImplementationType, "未命中 active profile", collector, logger);
            return;
        }

        foreach (var condition in descriptor.Conditions)
        {
            if (condition.Matches(conditionContext))
            {
                continue;
            }

            RecordSkip(
                skipped,
                descriptor.ImplementationType,
                $"条件不满足：{condition.GetType().Name}",
                collector,
                logger);
            return;
        }

        backend.Register(new BeanRegistration
        {
            ImplementationType = descriptor.ImplementationType,
            Services = descriptor.Services,
            Lifetime = descriptor.Lifetime,
            IsPrimary = descriptor.IsPrimary,
            IsLazy = descriptor.IsLazy,
            IsOpenGeneric = descriptor.IsOpenGeneric,
            InitMethod = descriptor.InitMethod,
            DestroyMethod = descriptor.DestroyMethod,
            DependsOn = descriptor.DependsOn,
            DiagnosticName = descriptor.DisplayName,
            Descriptor = descriptor,
        });

        beanNames.Add(descriptor.DisplayName);

        if (logger.IsEnabled(SharpBootLogLevel.Debug))
        {
            logger.Log(
                SharpBootLogLevel.Debug,
                $"注册 {descriptor.DisplayName} -> {descriptor.Services.Count} 个服务键"
                + $"（{descriptor.Lifetime}，来源 {descriptor.Source}）");
        }
    }

    private static void RunModules(
        IReadOnlyList<IIocModule> modules,
        RegistrationContext registration,
        ISharpBootLogger logger)
    {
        foreach (var module in modules)
        {
            if (module is not IocModule rich)
            {
                continue;
            }

            logger.Log(SharpBootLogLevel.Debug, $"执行模块 {module.GetType().Name}");
            rich.Configure(registration);
        }
    }

    private static void RunRegistrars(
        IReadOnlyList<PendingRegistrar> registrars,
        RegistrationContext registration,
        ISharpBootLogger logger)
    {
        foreach (var pending in registrars)
        {
            if (Activator.CreateInstance(pending.RegistrarType) is not IImportBeanDefinitionRegistrar registrar)
            {
                continue;
            }

            logger.Log(
                SharpBootLogLevel.Debug,
                $"执行注册器 {pending.RegistrarType.Name}（来自 {pending.ImportingType.Name}）");

            registrar.RegisterBeanDefinitions(registration, pending.ImportingType);
        }
    }

    private static void Flush(
        RegistrationContext registration,
        IContainerBackend backend,
        ISharpBootLogger logger)
    {
        foreach (var item in registration.DrainRegistrations())
        {
            backend.Register(item);
            logger.Log(SharpBootLogLevel.Debug, $"模块/注册器登记 {item}");
        }
    }

    private static bool IsProfileActive(ComponentDescriptor descriptor, IReadOnlyCollection<string> activeProfiles)
    {
        if (descriptor.Profiles.Count == 0)
        {
            return true;
        }

        return descriptor.Profiles.Any(profile => profile.Negate
            ? !profile.Profiles.Any(activeProfiles.Contains)
            : profile.Profiles.Any(activeProfiles.Contains));
    }

    private static bool IsProfileActive(Type type, IReadOnlyCollection<string> activeProfiles)
    {
        var profiles = type
            .GetCustomAttributes(typeof(ProfileAttribute), inherit: true)
            .Cast<ProfileAttribute>()
            .ToArray();

        if (profiles.Length == 0)
        {
            return true;
        }

        return profiles.Any(profile => profile.Negate
            ? !profile.Profiles.Any(activeProfiles.Contains)
            : profile.Profiles.Any(activeProfiles.Contains));
    }

    private static void RecordSkip(
        List<RegistrationEntry> skipped,
        Type type,
        string reason,
        ISharpBootDiagnostics collector,
        ISharpBootLogger logger)
    {
        skipped.Add(new RegistrationEntry
        {
            Type = type,
            DisplayName = type.Name,
            Decision = RegistrationDecision.Skipped,
            Reason = reason,
        });

        collector.Write(new SharpBootDiagnostic
        {
            Level = SharpBootDiagnosticLevel.Information,
            Code = DiagnosticCodes.ConditionNotMatched,
            Message = $"{type.Name} 跳过：{reason}",
            Source = type,
        });

        logger.Log(SharpBootLogLevel.Debug, $"跳过 {type.Name}：{reason}");
    }

    private static ScanOptions WithLogger(ScanOptions options, ISharpBootLogger logger)
        => new()
        {
            Assemblies = options.Assemblies,
            RootTypes = options.RootTypes,
            NamespacePrefixes = options.NamespacePrefixes,
            ActiveProfiles = options.ActiveProfiles,
            DefaultLifetime = options.DefaultLifetime,
            IncludeSelfAsService = options.IncludeSelfAsService,
            IncludeInterfacesAsServices = options.IncludeInterfacesAsServices,
            IncludeBaseClassAsService = options.IncludeBaseClassAsService,
            ExcludedServiceTypes = options.ExcludedServiceTypes,
            ExcludedAutoConfigurations = options.ExcludedAutoConfigurations,
            ExcludedAutoConfigurationNames = options.ExcludedAutoConfigurationNames,
            Logger = logger,
            CollectReport = options.CollectReport,
        };

    private static RegistrationReport WithBackend(
        RegistrationReport report,
        string backendName,
        IReadOnlyList<RegistrationEntry> extraSkipped)
    {
        // 条件装配在「注册阶段」才求值，扫描报告此时还不知道最终决定。
        // 合并时把最终被跳过的类型从「已注册」里剔除，否则同一类型会同时出现在两节，
        // 让报告自相矛盾（报告是给人排查用的，准确性优先）。
        var skippedTypes = extraSkipped.Select(static entry => entry.Type).ToHashSet();
        var registered = new List<RegistrationEntry>(report.Registered.Count);
        foreach (var entry in report.Registered)
        {
            if (!skippedTypes.Contains(entry.Type))
            {
                registered.Add(WithOrder(entry, registered.Count));
            }
        }

        return new RegistrationReport
        {
            BackendName = backendName,
            Assemblies = report.Assemblies,
            NamespacePrefixes = report.NamespacePrefixes,
            ActiveProfiles = report.ActiveProfiles,
            Registered = registered,
            Skipped = [.. report.Skipped, .. extraSkipped],
            AutoConfigurations = report.AutoConfigurations,
            ExcludedAutoConfigurations = report.ExcludedAutoConfigurations,
            ScanDuration = report.ScanDuration,
            Diagnostics = report.Diagnostics,
        };
    }

    /// <summary>复制一条注册记录并改写顺序号（剔除条目后保持编号连续）。</summary>
    private static RegistrationEntry WithOrder(RegistrationEntry entry, int order) => new()
    {
        Type = entry.Type,
        DisplayName = entry.DisplayName,
        Decision = entry.Decision,
        Source = entry.Source,
        Services = entry.Services,
        Lifetime = entry.Lifetime,
        InjectionPointCount = entry.InjectionPointCount,
        Reason = entry.Reason,
        Order = order,
    };

    /// <summary>
    /// 把诊断同时写入引擎收集列表与外部处理器。
    /// </summary>
    private sealed class DiagnosticCollector : ISharpBootDiagnostics
    {
        private readonly List<SharpBootDiagnostic> _sink;
        private readonly ISharpBootDiagnostics? _forward;

        internal DiagnosticCollector(List<SharpBootDiagnostic> sink, ISharpBootDiagnostics? forward)
        {
            _sink = sink;
            _forward = forward;
        }

        public void Write(SharpBootDiagnostic diagnostic)
        {
            ArgumentNullException.ThrowIfNull(diagnostic);
            _sink.Add(diagnostic);
            _forward?.Write(diagnostic);
        }
    }
}
