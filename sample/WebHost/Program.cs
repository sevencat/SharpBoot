using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.Configuration.Microsoft;
using SharpBoot.Host;
using SharpBoot.Samples.WebHost;

var builder = WebApplication.CreateBuilder(args);

// 把宿主容器换成 SharpBoot：引擎配置在这里给出，服务集合由宿主稍后交进来。
builder.Host.UseServiceProviderFactory(
    new SharpBootContainerBuilder()
        .UseBackend(activator => new AutofacContainerBackend(activator))
        .Configure(engine => engine
            .ScanAssemblies(typeof(Program).Assembly)
            .UseConfiguration(new MicrosoftConfigurationView(builder.Configuration))
            .UseLogger(TextWriterSharpBootLogger.ToConsole(SharpBootLogLevel.Information))
            .UseDiagnostics(new ConsoleDiagnostics())));

// 普通 MS.DI 注册照常可用：AddScoped → 每请求一个，AddSingleton → 全局一个。
builder.Services.AddSingleton<IClock, SystemClock>();

var app = builder.Build();

// 端点参数由 SharpBoot 容器解析：扫描来的组件与 DI 注册的服务可以混用。
app.MapGet("/", (GreetingService greeting, RequestStamp stamp, IClock clock) =>
    Results.Text($"{greeting.Text}（请求 {stamp.Id}，于 {clock.Now:O}）"));

app.MapGet("/scoped", (RequestStamp first, IServiceProvider services) =>
{
    // 同一个请求就是一个 IServiceScope，RequestServices 里拿到的是同一实例。
    var second = services.GetRequiredService<RequestStamp>();
    return Results.Text($"同一请求内同一实例: {ReferenceEquals(first, second)}");
});

app.Run();

/// <summary>把诊断写到标准错误。</summary>
internal sealed class ConsoleDiagnostics : ISharpBootDiagnostics
{
    /// <inheritdoc />
    public void Write(SharpBootDiagnostic diagnostic)
        => Console.Error.WriteLine(diagnostic);
}

/// <summary>普通 DI 注册的时钟（没有 <c>[Component]</c> 元数据，只有构造器注入语义）。</summary>
public interface IClock
{
    /// <summary>当前时间。</summary>
    DateTimeOffset Now { get; }
}

/// <summary><see cref="IClock"/> 的实现。</summary>
public sealed class SystemClock : IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.Now;
}
