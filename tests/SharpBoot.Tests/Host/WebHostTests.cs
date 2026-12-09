using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpBoot.Autofac;
using SharpBoot.DryIoc;
using SharpBoot.Host;
using SharpBoot.Tests.Backend;

namespace SharpBoot.Tests.Host;

/// <summary>
/// ASP.NET Core 集成：真实 <see cref="WebApplication"/> + Kestrel 驱动 SharpBoot 容器。
/// </summary>
/// <remarks>
/// <para>
/// 用真实 HTTP 而不是模拟：控制器激活、请求作用域、`RequestServices`、响应结束后的释放
/// 这些只有跑通整条管道才能验证。
/// </para>
/// <para>
/// 端口用 <c>http://127.0.0.1:0</c> 让系统分配，避免测试之间抢端口。
/// </para>
/// </remarks>
public sealed class WebHostTests
{
    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static WebApplication CreateApp(string backend)
    {
        var builder = WebApplication.CreateBuilder();

        // 关掉启动日志噪音。
        builder.Logging.ClearProviders();

        builder.Host.UseServiceProviderFactory(
            new SharpBootContainerBuilder()
                .UseBackend(activator => backend == "DryIoc"
                    ? new DryIocContainerBackend(activator)
                    : new AutofacContainerBackend(activator))
                .Configure(engine => engine.Scan(
                    typeof(WebHostTests).Assembly,
                    "SharpBoot.Tests.Host")));

        builder.Services.AddControllers()
            .AddApplicationPart(typeof(ProbeController).Assembly);
        builder.Services.AddScoped<RequestScoped>();
        builder.Services.AddSingleton<ActionDependency>();
        builder.Services.AddSingleton<IWebPlugin, PluginA>();
        builder.Services.AddSingleton<IWebPlugin, PluginB>();
        builder.Services.AddSingleton<PluginRegistry>();

        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.MapControllers();

        return app;
    }

    private static string BaseUrl(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses;
        Assert.NotNull(addresses);
        return addresses!.First();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 控制器由容器激活且可注入扫描组件与请求级服务(string backend)
    {
        await using var app = CreateApp(backend);
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        var response = await client.GetAsync("/api/probe");
        var body = await response.Content.ReadAsStringAsync();
        Console.WriteLine($"status={response.StatusCode} body={body}");

        // 控制器构造器里的两个依赖都注入成功：扫描来的 scoped 组件 + AddScoped 注册。
        Assert.StartsWith("web-dep:", body, StringComparison.Ordinal);

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 请求作用域每个请求一个实例(string backend)
    {
        await using var app = CreateApp(backend);
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        var first = await client.GetStringAsync("/api/probe");
        var second = await client.GetStringAsync("/api/probe");

        // 两次请求的 RequestScoped 实例标识必须不同（每请求一个）。
        var firstId = first["web-dep:".Length..];
        var secondId = second["web-dep:".Length..];
        Assert.NotEqual(firstId, secondId);

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 请求结束后释放该作用域内的可释放对象(string backend)
    {
        WebTrace.Reset();

        await using var app = CreateApp(backend);
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        _ = await client.GetStringAsync("/api/probe");

        // 响应完成后作用域应被释放。
        Assert.Contains("scoped.dispose", WebTrace.Snapshot());

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task MinimalApi可从RequestServices解析Bean(string backend)
    {
        await using var app = CreateApp(backend);

        // [FromServices] 走 RequestServices，依赖的是我们的 IServiceProvider。
        app.MapGet("/minimal", ([FromServices] SharpBoot.Tests.Host.IWebDependency dep,
            [FromServices] RequestScoped scoped) => $"{dep.Id}:{scoped.Id:N}");

        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        var body = await client.GetStringAsync("/minimal");

        Assert.StartsWith("web-dep:", body, StringComparison.Ordinal);

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 多注册通过IEnumerable收集(string backend)
    {
        await using var app = CreateApp(backend);
        await app.StartAsync();

        var registry = app.Services.GetRequiredService<PluginRegistry>();

        Assert.Equal(2, registry.Plugins.Count);
        Assert.Equal(["a", "b"], registry.Plugins.Select(static p => p.Id).OrderBy(static id => id));

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 中间件可从HttpContext解析Bean(string backend)
    {
        await using var app = CreateApp(backend);

        app.Use(async (context, next) =>
        {
            var dep = context.RequestServices.GetRequiredService<IWebDependency>();
            context.Response.Headers["X-Dep"] = dep.Id;
            await next();
        });

        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        var response = await client.GetAsync("/api/probe");

        Assert.Equal("web-dep", response.Headers.GetValues("X-Dep").Single());

        await app.StopAsync();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public async Task 控制器动作可注入依赖(string backend)
    {
        await using var app = CreateApp(backend);

        app.MapGet("/action", ([FromServices] ActionDependency dependency) => dependency.Id);

        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl(app)) };
        Assert.Equal("action-dep", await client.GetStringAsync("/action"));

        await app.StopAsync();
    }
}
