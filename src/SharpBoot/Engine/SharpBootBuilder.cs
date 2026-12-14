using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Containers;
using SharpBoot.Scanning;

namespace SharpBoot.Engine;

/// <summary>
/// 启动构建器：链式收集配置，最后由 <see cref="Build"/> 交给引擎。
/// </summary>
/// <example>
/// <code>
/// var app = new SharpBootBuilder()
///     .Scan(typeof(Program).Assembly, "MyApp")
///     .UseConfiguration(configuration.AsSharpBootView())
///     .UseBackend(activator =&gt; new AutofacContainerBackend(activator))
///     .AddModule(new MyIocModule())
///     .Build();
/// </code>
/// </example>
public sealed class SharpBootBuilder
{
    private readonly List<Assembly> _assemblies = [];
    private readonly List<Type> _rootTypes = [];
    private readonly List<string> _namespaces = [];
    private readonly List<string> _profiles = [];
    private readonly List<Type> _excludedAutoConfigurations = [];
    private readonly List<string> _excludedAutoConfigurationNames = [];
    private readonly List<IIocModule> _modules = [];

    private IConfigurationView _configuration = InMemoryConfigurationView.Empty;
    private IPropertyResolver? _propertyResolver;
    private IExpressionEngine? _expressions;
    private ISharpBootDiagnostics? _diagnostics;
    private ISharpBootLogger _logger = NullSharpBootLogger.Instance;
    private Func<IBeanActivator, IContainerBackend>? _backendFactory;
    private IProxyFactory _proxyFactory = Aop.DispatchProxyFactory.Instance;
    private BeanLifetime _defaultLifetime = BeanLifetime.Singleton;
    private bool _allowEmptyScan;
    private bool _collectReport;

    /// <summary>指定要扫描的程序集。</summary>
    /// <param name="assemblies">程序集列表。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder ScanAssemblies(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        _assemblies.AddRange(assemblies);
        return this;
    }

    /// <summary>指定根类型，扫描其所在程序集并应用其上的 <c>[ComponentScan]</c>。</summary>
    /// <param name="rootTypes">根类型。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder ScanTypes(params Type[] rootTypes)
    {
        ArgumentNullException.ThrowIfNull(rootTypes);
        _rootTypes.AddRange(rootTypes);
        return this;
    }

    /// <summary>
    /// 指定程序集并限定命名空间前缀。
    /// </summary>
    /// <param name="assembly">程序集。</param>
    /// <param name="namespacePrefixes">命名空间前缀。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder Scan(Assembly assembly, params string[] namespacePrefixes)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        _assemblies.Add(assembly);
        if (namespacePrefixes.Length > 0)
        {
            _namespaces.AddRange(namespacePrefixes);
        }

        return this;
    }

    /// <summary>限定扫描的命名空间前缀。</summary>
    /// <param name="prefixes">前缀。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder InNamespaces(params string[] prefixes)
    {
        ArgumentNullException.ThrowIfNull(prefixes);
        _namespaces.AddRange(prefixes);
        return this;
    }

    /// <summary>设置配置视图。</summary>
    /// <param name="configuration">配置视图。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseConfiguration(IConfigurationView configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        return this;
    }

    /// <summary>设置自定义配置值解析器；不设置时按配置视图创建占位符解析器。</summary>
    /// <param name="resolver">解析器。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UsePropertyResolver(IPropertyResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _propertyResolver = resolver;
        return this;
    }

    /// <summary>设置表达式引擎，供 <c>#{}</c> 与条件表达式使用。</summary>
    /// <param name="engine">引擎。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseExpressions(IExpressionEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _expressions = engine;
        return this;
    }

    /// <summary>
    /// 设置容器后端工厂。工厂接收引擎构造的激活器。
    /// </summary>
    /// <param name="factory">工厂。</param>
    /// <returns>构建器。</returns>
    /// <remarks>
    /// 不调用也能量构建：默认使用内置后端 <see cref="SharpBoot.Containers.SharpBootContainerBackend"/>。
    /// 只有接入自定义后端时才需要显式设置。
    /// </remarks>
    public SharpBootBuilder UseBackend(Func<IBeanActivator, IContainerBackend> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _backendFactory = factory;
        return this;
    }

    /// <summary>设置代理工厂。默认使用 <c>DispatchProxy</c>；传 <see cref="NullProxyFactory"/> 可关闭 AOP。</summary>
    /// <param name="proxyFactory">代理工厂。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseProxyFactory(IProxyFactory proxyFactory)
    {
        ArgumentNullException.ThrowIfNull(proxyFactory);
        _proxyFactory = proxyFactory;
        return this;
    }

    /// <summary>设置已激活的 profile。</summary>
    /// <param name="profiles">profile 名称。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseProfiles(params string[] profiles)    {
        ArgumentNullException.ThrowIfNull(profiles);
        _profiles.AddRange(profiles);
        return this;
    }

    /// <summary>设置全局默认生命周期，默认 <see cref="BeanLifetime.Singleton"/>。</summary>
    /// <param name="lifetime">生命周期。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseDefaultLifetime(BeanLifetime lifetime)
    {
        _defaultLifetime = lifetime;
        return this;
    }

    /// <summary>添加模块。</summary>
    /// <param name="module">模块。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder AddModule(IIocModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _modules.Add(module);
        return this;
    }

    /// <summary>排除自动配置。</summary>
    /// <param name="types">要排除的自动配置类型。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder ExcludeAutoConfigurations(params Type[] types)
    {
        ArgumentNullException.ThrowIfNull(types);
        _excludedAutoConfigurations.AddRange(types);
        return this;
    }

    /// <summary>按类名排除自动配置。</summary>
    /// <param name="names">全名或简单名。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder ExcludeAutoConfigurations(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _excludedAutoConfigurationNames.AddRange(names);
        return this;
    }

    /// <summary>设置诊断输出目标。</summary>
    /// <param name="diagnostics">诊断目标。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseDiagnostics(ISharpBootDiagnostics diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        _diagnostics = diagnostics;
        return this;
    }

    /// <summary>设置装配日志输出目标。</summary>
    /// <param name="logger">日志目标。</param>
    /// <returns>构建器。</returns>
    public SharpBootBuilder UseLogger(ISharpBootLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        return this;
    }

    /// <summary>收集完整装配报告。</summary>
    /// <returns>构建器。</returns>
    public SharpBootBuilder CollectReport()
    {
        _collectReport = true;
        return this;
    }

    /// <summary>
    /// 允许不指定扫描范围。
    /// </summary>
    /// <returns>构建器。</returns>
    /// <remarks>
    /// 正常场景不需要：不扫描通常是「忘了调 Scan」的失误，因此默认报错并给出提示。
    /// 宿主集成（<c>Sevencat.SharpBoot.Host</c>）的注册全部来自 <c>IServiceCollection</c>，
    /// 没有任何组件需要扫描，用它显式放开限制。
    /// </remarks>
    public SharpBootBuilder AllowEmptyScan()
    {
        _allowEmptyScan = true;
        return this;
    }

    /// <summary>构建并启动。</summary>
    /// <returns>启动结果。</returns>
    /// <exception cref="InvalidOperationException">没有指定扫描范围。</exception>
    /// <remarks>
    /// 未调用 <see cref="UseBackend"/> 时使用内置容器后端，因此控制台项目通常只需要
    /// <c>new SharpBootBuilder().ScanTypes(typeof(Program)).Build()</c>。
    /// </remarks>
    public SharpBootApplication Build()
    {
        // 默认后端在 Build 时才确定，而不是在构造函数里：
        // 这样 UseBackend 的覆盖语义与其它配置项一致（后设置者生效）。
        var backendFactory = _backendFactory ?? SharpBootContainerBackend.Create;

        if (!_allowEmptyScan && _assemblies.Count == 0 && _rootTypes.Count == 0)
        {
            throw new InvalidOperationException(
                "未指定扫描范围；请调用 Scan(assembly, ...) 或 ScanTypes(typeof(Program))。"
                + "本框架不做隐式程序集发现。");
        }

        var options = new SharpBootOptions
        {
            Scan = new ScanOptions
            {
                Assemblies = _assemblies,
                RootTypes = _rootTypes,
                NamespacePrefixes = _namespaces,
                ActiveProfiles = _profiles,
                DefaultLifetime = _defaultLifetime,
                ExcludedAutoConfigurations = _excludedAutoConfigurations,
                ExcludedAutoConfigurationNames = _excludedAutoConfigurationNames,
                Logger = _logger,
                CollectReport = _collectReport,
            },
            Configuration = _configuration,
            PropertyResolver = _propertyResolver,
            Expressions = _expressions,
            Diagnostics = _diagnostics,
            Logger = _logger,
            BackendFactory = backendFactory,
            Modules = _modules,
            ProxyFactory = _proxyFactory,
        };

        return SharpBootEngine.Start(options);
    }
}
