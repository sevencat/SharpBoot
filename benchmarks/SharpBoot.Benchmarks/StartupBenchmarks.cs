using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Engine;

namespace SharpBoot.Benchmarks;

/// <summary>
/// 启动开销：扫描程序集 → 注册 → 建容器 → 预实例化单例的完整一轮。
/// </summary>
/// <remarks>
/// <para>
/// 每次迭代都真的重建容器（<see cref="SharpBootApplication"/> 用完即释放），
/// 因此这一项测的是「应用启动一次」的成本，不是解析成本。
/// </para>
/// <para>
/// 迭代数与预热刻意调小：单次耗时为毫秒级，默认的 100 万次调用没有意义。
/// </para>
/// </remarks>
[MemoryDiagnoser]
[MinIterationCount(3)]
[MaxIterationCount(8)]
public class StartupBenchmarks
{
    [Benchmark(Baseline = true)]
    public int SharpBoot_Startup()
    {
        using var app = new SharpBootBuilder()
            .ScanTypes(typeof(StartupBenchmarks))
            .Build();

        return app.RegisteredBeanNames.Count;
    }

    [Benchmark]
    public int MsDi_Startup()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILeaf, Leaf>();
        services.AddSingleton<IMiddle, Middle>();
        services.AddSingleton<IRoot, Root>();
        services.AddSingleton<IPlugin, PluginA>();
        services.AddSingleton<IPlugin, PluginB>();
        services.AddSingleton<IPlugin, PluginC>();

        using var provider = services.BuildServiceProvider();
        return services.Count;
    }
}
