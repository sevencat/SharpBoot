using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Engine;

namespace SharpBoot.Benchmarks;

/// <summary>
/// 解析开销：同一套组件分别在 SharpBoot 内置后端与 MS.DI 上解析。
/// </summary>
/// <remarks>
/// <para>
/// 两个容器都在 <see cref="GlobalSetupAttribute"/> 里构建一次，基准内只测解析本身。
/// 为了公平，SharpBoot 走 <c>SharpBootApplication.Resolve&lt;T&gt;()</c>（最外层装饰器路径），
/// MS.DI 走 <c>GetRequiredService&lt;T&gt;()</c>，都是各自最常用的入口。
/// </para>
/// <para>
/// 单例基准把 SharpBoot 设为 Baseline，因此报告里的 Ratio 列 = SharpBoot / MS.DI。
/// Ratio &gt; 1 表示我们更慢。
/// </para>
/// </remarks>
[MemoryDiagnoser]
public class ResolveBenchmarks
{
    private SharpBootApplication _app = null!;
    private IServiceProvider _msdi = null!;
    private SharpBoot.Abstractions.IServiceScope _scope = null!;
    private Microsoft.Extensions.DependencyInjection.IServiceScope _msdiScope = null!;

    [GlobalSetup]
    public void Setup()
    {
        _app = new SharpBootBuilder()
            .ScanTypes(typeof(ResolveBenchmarks))
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<ILeaf, Leaf>();
        services.AddSingleton<IMiddle, Middle>();
        services.AddSingleton<IRoot, Root>();
        services.AddSingleton<IPlugin, PluginA>();
        services.AddSingleton<IPlugin, PluginB>();
        services.AddSingleton<IPlugin, PluginC>();
        services.AddScoped<ScopedUnit>();
        services.AddTransient<PrototypeUnit>();

        _msdi = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = false });

        _scope = _app.Container.CreateScope();
        _msdiScope = _msdi.CreateScope();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _scope.Dispose();
        _msdiScope.Dispose();
        (_msdi as IDisposable)?.Dispose();
        _app.Dispose();
    }

    /// <summary>单例解析（无依赖），最纯粹的一次字典查找。</summary>
    /// <remarks>
    /// 两侧都解析**接口**而不是具体类型：MS.DI 的 <c>AddSingleton&lt;ILeaf, Leaf&gt;()</c>
    /// 只登记了 <c>ILeaf</c>，解析具体类型会抛异常（这正是第一版基准里两项为 NA 的原因）。
    /// </remarks>
    [Benchmark(Baseline = true)]
    public ILeaf SharpBoot_Singleton() => _app.Resolve<ILeaf>();

    /// <inheritdoc cref="SharpBoot_Singleton"/>
    [Benchmark]
    public ILeaf MsDi_Singleton() => _msdi.GetRequiredService<ILeaf>();

    /// <summary>三层依赖图的根解析（单例缓存命中，不重建）。</summary>
    [Benchmark]
    public IRoot SharpBoot_Graph() => _app.Resolve<IRoot>();

    /// <inheritdoc cref="SharpBoot_Graph"/>
    [Benchmark]
    public IRoot MsDi_Graph() => _msdi.GetRequiredService<IRoot>();

    /// <summary>作用域内解析 Scoped 组件。</summary>
    [Benchmark]
    public ScopedUnit SharpBoot_Scoped() => _scope.Services.Resolve<ScopedUnit>();

    /// <inheritdoc cref="SharpBoot_Scoped"/>
    [Benchmark]
    public ScopedUnit MsDi_Scoped() => _msdiScope.ServiceProvider.GetRequiredService<ScopedUnit>();

    /// <summary>每次新建（Prototype / Transient），含一次激活。</summary>
    [Benchmark]
    public PrototypeUnit SharpBoot_Prototype() => _app.Resolve<PrototypeUnit>();

    /// <inheritdoc cref="SharpBoot_Prototype"/>
    [Benchmark]
    public PrototypeUnit MsDi_Prototype() => _msdi.GetRequiredService<PrototypeUnit>();

    /// <summary>集合解析：三个实现的数组。</summary>
    [Benchmark]
    public int SharpBoot_Collection() => _app.Container.ResolveAll<IPlugin>().Count;

    /// <inheritdoc cref="SharpBoot_Collection"/>
    [Benchmark]
    public int MsDi_Collection() => _msdi.GetServices<IPlugin>().Count();

    /// <summary>建作用域并销毁，等价「每个 HTTP 请求一个作用域」的固定开销。</summary>
    [Benchmark]
    public void SharpBoot_CreateScope()
    {
        using var scope = _app.Container.CreateScope();
    }

    /// <inheritdoc cref="SharpBoot_CreateScope"/>
    [Benchmark]
    public void MsDi_CreateScope()
    {
        using var scope = _msdi.CreateScope();
    }
}
