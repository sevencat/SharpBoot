using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.Configuration;
using SharpBoot.DryIoc;
using SharpBoot.Engine;
using SharpBoot.Host;
using SharpBoot.Tests.Backend;

// namespace 是 SharpBoot.Tests.Host，内含 "Host" 段会让 `Host.CreateDefaultBuilder()`
// 被解析成 SharpBoot.Tests.Host 命名空间里的类型（该类型不存在）。
// 因此把真实的 Host 静态类显式别名，避免依赖命名空间查找顺序。
using HostBuilder = Microsoft.Extensions.Hosting.Host;

namespace SharpBoot.Tests.Host;

/// <summary>
/// Generic Host 集成：真正的 <see cref="Host.CreateDefaultBuilder()"/> 驱动 SharpBoot 容器。
/// </summary>
/// <remarks>
/// 这里刻意用真实宿主而不是模拟：<c>UseServiceProviderFactory</c> 的调用顺序、
/// <see cref="IHostedService"/> 的启停、生命周期的触发都只有真实宿主才能验证。
/// </remarks>
public sealed class GenericHostTests
{
    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static IHostBuilder CreateBuilder(string backend)
        => HostBuilder.CreateDefaultBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["host:name"] = "generic-host-test" }))
            .UseServiceProviderFactory(
                new SharpBootContainerBuilder()
                    .UseBackend(activator => backend == "DryIoc"
                        ? new DryIocContainerBackend(activator)
                        : new AutofacContainerBackend(activator))
                    .Configure(engine => engine
                        .Scan(typeof(GenericHostTests).Assembly, "SharpBoot.Tests.Host")
                        .UseConfiguration(InMemoryConfigurationView.Empty)));

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 托管服务由宿主启动且能从容器取依赖(string backend)
    {
        HostTrace.Reset();

        using var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<TraceHostedService>())
            .Build();

        await host.StartAsync();

        var trace = HostTrace.Snapshot();
        Assert.Contains("HostedService.ctor", trace);
        Assert.Contains(trace, static entry => entry.StartsWith("HostedService.StartAsync", StringComparison.Ordinal));
        Assert.Contains("HostedService.dep=hosted-dep", trace);

        await host.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 停止托管服务时取消令牌可取消(string backend)
    {
        HostTrace.Reset();

        using var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<TraceHostedService>())
            .Build();

        await host.StartAsync();
        await host.StopAsync();

        Assert.Contains(HostTrace.Snapshot(), static e => e.StartsWith("HostedService.StopAsync", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 生命周期事件按顺序触发(string backend)
    {
        HostTrace.Reset();

        using var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<LifetimeObserver>())
            .Build();

        await host.StartAsync();
        Assert.Contains("ApplicationStarted", HostTrace.Snapshot());

        await host.StopAsync();
        var trace = HostTrace.Snapshot();
        Assert.Contains("ApplicationStopping", trace);
        Assert.Contains("ApplicationStopped", trace);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 框架服务可从容器解析(string backend)
    {
        using var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<TraceHostedService>())
            .Build();

        await host.StartAsync();

        var services = host.Services;
        Assert.NotNull(services.GetService<IConfiguration>());
        Assert.NotNull(services.GetService<IHostEnvironment>());
        Assert.NotNull(services.GetService<ILoggerFactory>());
        Assert.NotNull(services.GetService<IHostApplicationLifetime>());
        Assert.NotNull(services.GetService<IHostedService>());

        await host.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 宿主关闭时执行单例销毁回调且只执行一次(string backend)
    {
        HostTrace.Reset();

        var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<TraceHostedService>())
            .Build();

        await host.StartAsync();
        _ = host.Services.GetRequiredService<HostLifetimeBean>();

        HostTrace.Reset();
        await host.StopAsync();
        host.Dispose();

        var trace = HostTrace.Snapshot();

        // 注解回调先于 IDisposable。
        Assert.Contains("Bean.PreDestroy", trace);
        Assert.Contains("Bean.Dispose", trace);
        Assert.True(
            trace.ToList().IndexOf("Bean.PreDestroy") < trace.ToList().IndexOf("Bean.Dispose"),
            "PreDestroy 应先于 Dispose：" + string.Join(" -> ", trace));

        // 只执行一次（StopAsync 与 Dispose 都触发关闭流程时不能重复）。
        Assert.Equal(1, trace.Count(static e => e == "Bean.PreDestroy"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task SharpBoot扫描的组件可被宿主服务依赖(string backend)
    {
        using var host = CreateBuilder(backend)
            .ConfigureServices(services => services.AddHostedService<TraceHostedService>())
            .Build();

        await host.StartAsync();

        // TraceHostedService 的依赖 IHostedDependency 来自 SharpBoot 扫描（[Component]），
        // 说明两个来源的注册在同一个容器里共存。
        Assert.Equal("hosted-dep", host.Services.GetRequiredService<IHostedDependency>().Id);
        Assert.NotNull(host.Services.GetRequiredService<HostLifetimeBean>());

        await host.StopAsync();
    }
}
