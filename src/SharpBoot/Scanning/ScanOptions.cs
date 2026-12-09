using System.Reflection;
using SharpBoot.Abstractions;

namespace SharpBoot.Scanning;

/// <summary>
/// 扫描参数。默认不做任何隐式发现：必须显式给出程序集或根类型。
/// </summary>
/// <remarks>
/// 这是刻意的：<c>Autofac.Annotation</c> 默认加载输出目录下全部 DLL，既有启动开销，
/// 也会在 NativeAOT 下失效（裁剪器看不到反射发现的类型）。
/// </remarks>
public sealed class ScanOptions
{
    /// <summary>要扫描的程序集。</summary>
    public IReadOnlyList<Assembly> Assemblies { get; init; } = [];

    /// <summary>
    /// 根类型：其所在程序集会被扫描，其上的 <c>[ComponentScan]</c> 也会生效。
    /// </summary>
    public IReadOnlyList<Type> RootTypes { get; init; } = [];

    /// <summary>限定扫描的命名空间前缀；为空表示不限定。</summary>
    public IReadOnlyList<string> NamespacePrefixes { get; init; } = [];

    /// <summary>已激活的 profile，供 <c>[Profile]</c> 与条件求值使用。</summary>
    public IReadOnlyList<string> ActiveProfiles { get; init; } = [];

    /// <summary>全局默认生命周期，被类级 <c>[Scope]</c> 与组件注解覆盖。</summary>
    public BeanLifetime DefaultLifetime { get; init; } = BeanLifetime.Singleton;

    /// <summary>是否把实现类型自身作为服务，默认 <see langword="true"/>。</summary>
    public bool IncludeSelfAsService { get; init; } = true;

    /// <summary>是否把实现的接口作为服务，默认 <see langword="true"/>。</summary>
    public bool IncludeInterfacesAsServices { get; init; } = true;

    /// <summary>是否把基类作为服务，默认 <see langword="true"/>。</summary>
    public bool IncludeBaseClassAsService { get; init; } = true;

    /// <summary>
    /// 不作为服务暴露的接口。默认排除 <see cref="IDisposable"/> 与 <see cref="IAsyncDisposable"/>，
    /// 否则每个可释放组件都会成为它们的候选，导致解析歧义。
    /// </summary>
    public IReadOnlyCollection<Type> ExcludedServiceTypes { get; init; } =
        [typeof(IDisposable), typeof(IAsyncDisposable)];

    /// <summary>
    /// 要排除的自动配置类型，对应 Spring 的 <c>spring.autoconfigure.exclude</c>。
    /// </summary>
    /// <remarks>
    /// 被排除的自动配置连同它产出的 <c>@Bean</c> 一起不注册。
    /// 用户通常应该用 <c>[ConditionalOnMissingBean]</c> 覆盖，而不是排除——排除会让
    /// 依赖该自动配置的其它自动配置失去前提。
    /// </remarks>
    public IReadOnlyCollection<Type> ExcludedAutoConfigurations { get; init; } = [];

    /// <summary>
    /// 要排除的自动配置类名（全名或简单名），用于引用不直接可见的程序集里的类型。
    /// </summary>
    public IReadOnlyCollection<string> ExcludedAutoConfigurationNames { get; init; } = [];

    /// <summary>
    /// 装配期日志输出目标。默认不输出。
    /// </summary>
    /// <remarks>
    /// 用 <see cref="SharpBootLogLevel.Information"/> 级别可以看到每个程序集与每个组件的注册结果；
    /// <see cref="SharpBootLogLevel.Debug"/> 会额外输出条件求值与注入点明细。
    /// 日志不占用额外内存（不保留历史），需要完整快照时用 <see cref="CollectReport"/>。
    /// </remarks>
    public ISharpBootLogger Logger { get; init; } = NullSharpBootLogger.Instance;

    /// <summary>
    /// 是否收集完整的装配报告（<see cref="ScanResult.Report"/>）。
    /// </summary>
    /// <remarks>
    /// 默认关闭：报告要为每条决策保留文本描述与类型引用，扫描大程序集时有可观开销。
    /// 排障或写启动诊断面板时打开，并可用 <c>RegistrationReport.ToText()</c> 直接输出。
    /// </remarks>
    public bool CollectReport { get; init; }

    /// <summary>用程序集列表创建参数。</summary>
    /// <param name="assemblies">要扫描的程序集。</param>
    /// <returns>扫描参数。</returns>
    public static ScanOptions ForAssemblies(params Assembly[] assemblies)
        => new() { Assemblies = assemblies ?? [] };

    /// <summary>用根类型创建参数，扫描这些类型所在程序集。</summary>
    /// <param name="rootTypes">根类型。</param>
    /// <returns>扫描参数。</returns>
    public static ScanOptions ForRootTypes(params Type[] rootTypes)
        => new() { RootTypes = rootTypes ?? [] };
}
