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
