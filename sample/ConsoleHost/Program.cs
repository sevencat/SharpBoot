using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Autofac;
using SharpBoot.Configuration.Microsoft;
using SharpBoot.Engine;

namespace SharpBoot.Samples.ConsoleHost;

/// <summary>
/// 控制台示例：最小可运行的 <see cref="SharpBootBuilder"/> 用法。
/// </summary>
/// <remarks>
/// 展示了配置来源（JSON + 环境变量 + 命令行）、装配日志、诊断输出与装配报告。
/// 运行后先打印报告，再解析两个组件；退出时 <c>using</c> 触发单例销毁回调。
/// </remarks>
internal static class Program
{
    private static void Main(string[] args)
    {
        // 配置来源按顺序叠加：后面的覆盖前面的。
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables(prefix: "SHARPBOOT_")
            .AddCommandLine(args)
            .Build();

        using var app = new SharpBootBuilder()
            .ScanTypes(typeof(Program))
            .UseConfiguration(new MicrosoftConfigurationView(configuration))
            .UseLogger(TextWriterSharpBootLogger.ToConsole(SharpBootLogLevel.Debug))
            .UseDiagnostics(new ConsoleDiagnostics())
            .CollectReport()
            .UseBackend(activator => new AutofacContainerBackend(activator))
            .Build();

        // 装配报告含注册表与「条件不满足」的跳过原因；未开启 CollectReport 时为 null。
        Console.WriteLine(app.Report?.ToText());

        Console.WriteLine(app.Resolve<GreetingService>().Greet());

        using var scope = app.Container.CreateScope();
        var first = scope.Services.Resolve<RequestId>();
        var second = scope.Services.Resolve<RequestId>();
        Console.WriteLine($"同一作用域内是同一实例: {ReferenceEquals(first, second)}（{first.Value}）");
    }
}

/// <summary>把诊断写到标准错误，便于与应用日志分开。</summary>
internal sealed class ConsoleDiagnostics : ISharpBootDiagnostics
{
    /// <inheritdoc />
    public void Write(SharpBootDiagnostic diagnostic)
        => Console.Error.WriteLine(diagnostic);
}

/// <summary>从配置读取问候语的可注入组件。</summary>
[Component]
public sealed class GreetingService
{
    private readonly string _greeting;

    /// <summary>创建实例。</summary>
    /// <param name="greeting">问候语，来自配置键 <c>app.greeting</c>，缺省 <c>hello</c>。</param>
    public GreetingService([Value("${app.greeting:hello}")] string greeting)
        => _greeting = greeting;

    /// <summary>生成问候语。</summary>
    /// <returns>问候文本。</returns>
    public string Greet() => $"{_greeting} from SharpBoot console sample";
}

/// <summary>Scoped 组件：同一个作用域内只创建一次。</summary>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class RequestId
{
    /// <summary>本次作用域的标识。</summary>
    public Guid Value { get; } = Guid.NewGuid();
}

/// <summary>
/// 条件不满足时会被跳过。默认配置里 <c>features.extra=false</c>，
/// 因此装配报告的「已跳过」一节会给出原因。
/// </summary>
[Component]
[ConditionalOnProperty("features.extra", HavingValue = "true")]
public sealed class OptionalFeature
{
}
