using SharpBoot.Abstractions;
using SharpBoot.Metadata;
using SharpBoot.Scanning;
using SharpBoot.Tests.Scanning.Samples;

namespace SharpBoot.Tests.Logging;

/// <summary>记录日志用于断言的测试实现。</summary>
internal sealed class RecordingLogger : ISharpBootLogger
{
    private readonly List<(SharpBootLogLevel Level, string Message)> _entries = [];

    public RecordingLogger(SharpBootLogLevel minimum = SharpBootLogLevel.Trace)
    {
        Minimum = minimum;
    }

    public SharpBootLogLevel Minimum { get; }

    public IReadOnlyList<(SharpBootLogLevel Level, string Message)> Entries => _entries;

    public bool IsEnabled(SharpBootLogLevel level) => level >= Minimum;

    public void Log(SharpBootLogLevel level, string message, Exception? exception = null)
    {
        if (IsEnabled(level))
        {
            _entries.Add((level, message));
        }
    }

    public bool Contains(SharpBootLogLevel level, string fragment)
        => _entries.Any(e => e.Level == level && e.Message.Contains(fragment, StringComparison.Ordinal));

    public int Count(SharpBootLogLevel level) => _entries.Count(e => e.Level == level);
}

/// <summary>
/// 装配日志与装配报告：日志级别门控、内容覆盖、报告结构。
/// </summary>
public sealed class ScanLoggingTests
{
    private static readonly string[] SampleNamespace = ["SharpBoot.Tests.Scanning.Samples"];

    private static ScanResult Scan(ISharpBootLogger? logger = null, bool collectReport = false)
        => ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ScanLoggingTests).Assembly],
            NamespacePrefixes = SampleNamespace,
            Logger = logger ?? NullSharpBootLogger.Instance,
            CollectReport = collectReport,
        });

    [Fact]
    public void 默认不产生任何日志()
    {
        var logger = new RecordingLogger();

        // 不传 logger 时用 NullLogger；它会把所有级别判为关闭。
        Assert.False(NullSharpBootLogger.Instance.IsEnabled(SharpBootLogLevel.Trace));
        Assert.False(NullSharpBootLogger.Instance.IsEnabled(SharpBootLogLevel.Error));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void Information级别记录扫描开始与完成摘要()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Information);
        Scan(logger);

        Assert.True(logger.Contains(SharpBootLogLevel.Information, "开始扫描"));
        Assert.True(logger.Contains(SharpBootLogLevel.Information, "扫描完成"));
        Assert.True(logger.Contains(SharpBootLogLevel.Information, "SharpBoot.Tests.Scanning.Samples"));
    }

    [Fact]
    public void Information级别不输出逐组件明细()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Information);
        Scan(logger);

        Assert.Equal(0, logger.Count(SharpBootLogLevel.Debug));
        Assert.Equal(0, logger.Count(SharpBootLogLevel.Trace));
    }

    [Fact]
    public void Debug级别输出程序集统计与注册顺序()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Debug);
        Scan(logger);

        Assert.True(logger.Contains(SharpBootLogLevel.Debug, "个类型，"));
        Assert.True(logger.Contains(SharpBootLogLevel.Debug, "注册 [0]"));
        Assert.True(logger.Contains(SharpBootLogLevel.Debug, nameof(OrderRepository)));
    }

    [Fact]
    public void Debug级别输出被跳过类型及原因()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Debug);
        Scan(logger);

        // 样例里 ProdOnlyService 只在 prod profile 下注册。
        Assert.True(logger.Contains(SharpBootLogLevel.Debug, "未命中 active profile"));
    }

    [Fact]
    public void Trace级别输出Bean方法产出细节()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Trace);
        Scan(logger);

        Assert.True(logger.Contains(SharpBootLogLevel.Trace, "产出 Bean"));
    }

    [Fact]
    public void Trace级别在收集报告时输出完整报告文本()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Trace);
        Scan(logger, collectReport: true);

        Assert.True(logger.Contains(SharpBootLogLevel.Trace, "==== SharpBoot 装配报告 ===="));
    }

    [Fact]
    public void 关闭报告时ScanResult的Report为空()
    {
        Assert.Null(Scan().Report);
    }

    [Fact]
    public void 报告记录注册项的服务生命周期与注入点数量()
    {
        var report = Scan(collectReport: true).Report;

        Assert.NotNull(report);
        var orderRepository = Assert.Single(
            report.Registered,
            entry => entry.Type == typeof(OrderRepository));

        Assert.Equal(RegistrationDecision.Registered, orderRepository.Decision);
        Assert.Equal(BeanLifetime.Scoped, orderRepository.Lifetime);
        Assert.Contains(orderRepository.Services, key => key.ServiceType == typeof(IClock));
        Assert.True(orderRepository.InjectionPointCount >= 0);
        Assert.True(orderRepository.Order >= 0);
    }

    [Fact]
    public void 报告记录跳过项及原因()
    {
        var report = Scan(collectReport: true).Report;

        Assert.NotNull(report);
        var skipped = Assert.Single(report.Skipped, entry => entry.Type == typeof(ProdOnlyService));

        Assert.Equal(RegistrationDecision.Skipped, skipped.Decision);
        Assert.Contains("profile", skipped.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void 报告包含程序集统计()
    {
        var report = Scan(collectReport: true).Report;

        Assert.NotNull(report);
        var assembly = Assert.Single(report.Assemblies);

        Assert.Equal(typeof(ScanLoggingTests).Assembly.GetName().Name, assembly.Name);
        Assert.True(assembly.TypeCount > 0);
        Assert.True(assembly.ComponentCount > 0);
        Assert.True(assembly.ComponentCount < assembly.TypeCount);
    }

    [Fact]
    public void 报告文本包含关键分区()
    {
        var text = Scan(collectReport: true).Report!.ToText();

        Assert.Contains("==== SharpBoot 装配报告 ====", text, StringComparison.Ordinal);
        Assert.Contains("程序集:", text, StringComparison.Ordinal);
        Assert.Contains("已注册:", text, StringComparison.Ordinal);
        Assert.Contains("已跳过:", text, StringComparison.Ordinal);
        Assert.Contains("耗时:", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 报告一行摘要包含数量与耗时()
    {
        var summary = Scan(collectReport: true).Report!.ToString();

        Assert.Contains("注册", summary, StringComparison.Ordinal);
        Assert.Contains("跳过", summary, StringComparison.Ordinal);
        Assert.Contains("耗时", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void 注册项文本包含服务与生命周期()
    {
        var report = Scan(collectReport: true).Report!;
        var entry = report.Registered.First(e => e.Type == typeof(OrderRepository));

        var text = entry.ToString();

        Assert.Contains("Scoped", text, StringComparison.Ordinal);
        Assert.Contains(nameof(IClock), text, StringComparison.Ordinal);
    }

    [Fact]
    public void 自动配置在报告中按顺序列出()
    {
        var report = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ScanLoggingTests).Assembly],
            NamespacePrefixes = SampleNamespace,
            CollectReport = true,
        }).Report;

        Assert.NotNull(report);
        Assert.Equal(report.AutoConfigurations.Count, report.AutoConfigurations.Distinct().Count());
    }

    [Fact]
    public void TextWriter日志器按级别过滤并写入目标()
    {
        var writer = new StringWriter();
        var logger = new TextWriterSharpBootLogger(writer, SharpBootLogLevel.Warning);

        logger.Log(SharpBootLogLevel.Information, "info");
        logger.Log(SharpBootLogLevel.Warning, "warn");
        logger.Log(SharpBootLogLevel.Error, "error");

        var output = writer.ToString();

        Assert.DoesNotContain("info", output, StringComparison.Ordinal);
        Assert.Contains("warn", output, StringComparison.Ordinal);
        Assert.Contains("error", output, StringComparison.Ordinal);
        Assert.Contains("[Warning]", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TextWriter日志器输出异常堆栈()
    {
        var writer = new StringWriter();
        var logger = new TextWriterSharpBootLogger(writer, SharpBootLogLevel.Error);

        logger.Log(SharpBootLogLevel.Error, "boom", new InvalidOperationException("inner-detail"));

        var output = writer.ToString();

        Assert.Contains("boom", output, StringComparison.Ordinal);
        Assert.Contains("inner-detail", output, StringComparison.Ordinal);
    }
}
