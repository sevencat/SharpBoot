using SharpBoot.Abstractions;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Engine.Samples;
using SharpBoot.Tests.Logging;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 引擎编排层的日志：启动各阶段、容器构建、预实例化与单次激活。
/// </summary>
public sealed class EngineLoggingTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static (SharpBootApplication App, RecordingLogger Logger) Build(SharpBootLogLevel level)
    {
        var logger = new RecordingLogger(level);

        var app = new SharpBootBuilder()
            .Scan(typeof(EngineLoggingTests).Assembly, SampleNamespace)
            .UseConfiguration(new InMemoryConfigurationView(new Dictionary<string, string?>
            {
                ["storage:root"] = "/data",
                ["lenient:port"] = "1",
            }))
            .UseBackend(activator => new SharpBootContainerBackend(activator))
            .UseLogger(logger)
            .Build();

        return (app, logger);
    }

    [Fact]
    public void Information级别记录扫描与启动摘要()
    {
        var (app, logger) = Build(SharpBootLogLevel.Information);

        using (app)
        {
            Assert.True(logger.Contains(SharpBootLogLevel.Information, "扫描完成"));
            Assert.True(logger.Contains(SharpBootLogLevel.Information, "容器后端"));
            Assert.True(logger.Contains(SharpBootLogLevel.Information, "启动完成"));
        }
    }

    [Fact]
    public void Debug级别记录两阶段边界()
    {
        var (app, logger) = Build(SharpBootLogLevel.Debug);

        using (app)
        {
            Assert.True(logger.Contains(SharpBootLogLevel.Debug, "扫描范围"));
            Assert.True(logger.Contains(SharpBootLogLevel.Debug, "容器构建完成"));
            Assert.True(logger.Contains(SharpBootLogLevel.Debug, "单例预实例化"));
        }
    }

    [Fact]
    public void Trace级别记录每次激活与耗时()
    {
        var (app, logger) = Build(SharpBootLogLevel.Trace);

        using (app)
        {
            var created = logger.Entries
                .Where(e => e.Message.Contains("创建", StringComparison.Ordinal))
                .Select(e => e.Message.Trim())
                .ToList();

            Assert.NotEmpty(created);
            Assert.Contains(created, m => m.Contains(nameof(UserStorage), StringComparison.Ordinal));

            Assert.Contains(
                logger.Entries,
                e => e.Message.Contains("耗时", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Warning级别不产生任何输出()
    {
        var (app, logger) = Build(SharpBootLogLevel.Warning);

        using (app)
        {
            Assert.Empty(logger.Entries);
        }
    }

    [Fact]
    public void 报告带后端名()
    {
        var logger = new RecordingLogger(SharpBootLogLevel.Information);

        var app = new SharpBootBuilder()
            .Scan(typeof(EngineLoggingTests).Assembly, SampleNamespace)
            .UseConfiguration(new InMemoryConfigurationView(new Dictionary<string, string?>
            {
                ["storage:root"] = "/data",
                ["lenient:port"] = "1",
            }))
            .UseBackend(activator => new SharpBootContainerBackend(activator))
            .UseLogger(logger)
            .CollectReport()
            .Build();

        using (app)
        {
            Assert.NotNull(app.Report);
            Assert.Equal("SharpBoot", app.Report!.BackendName);
        }
    }
}
