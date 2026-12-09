using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Autofac;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Tests.Engine.Samples;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 两阶段注册的编排行为：用户优先、自动配置兜底、条件可见性、模块与注册器。
/// </summary>
public sealed class SharpBootEngineTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static SharpBootBuilder CreateBuilder(
        IReadOnlyDictionary<string, string?>? values = null,
        params (string Key, string? Value)[] extra)
    {
        var config = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            // 样例里有 [ConfigurationProperties] 类型，单例 eager 预实例化会在启动期绑定它们，
            // 因此默认给足配置，避免与「编排行为」无关的绑定错误干扰断言。
            ["storage:root"] = "/data",
            ["storage:retryCount"] = "1",
            ["lenient:port"] = "1",
        };

        if (values is not null)
        {
            foreach (var pair in values)
            {
                config[pair.Key] = pair.Value;
            }
        }

        foreach (var (key, value) in extra)
        {
            config[key] = value;
        }

        return new SharpBootBuilder()
            .Scan(typeof(SharpBootEngineTests).Assembly, SampleNamespace)
            .UseConfiguration(new InMemoryConfigurationView(config))
            .UseBackend(activator => new AutofacContainerBackend(activator));
    }

    [Fact]
    public void 阶段一注册用户组件()
    {
        var app = CreateBuilder().Build();

        using var container = app.Container;
        Assert.Contains(nameof(UserStorage), app.RegisteredBeanNames);
        Assert.Equal("user", container.Resolve<IStorage>().Source);
    }

    [Fact]
    public void 自动配置的OnMissingBean被用户定义阻止()
    {
        var app = CreateBuilder().Build();

        using var container = app.Container;

        // 用户注册了 UserStorage，自动配置的默认实现不应生效。
        var storage = container.Resolve<IStorage>();
        Assert.Equal("user", storage.Source);
        Assert.Single(container.ResolveAll<IStorage>());
    }

    [Fact]
    public void 自动配置在用户之后注册因此能看到用户定义()
    {
        var app = CreateBuilder().Build();

        // StorageConsumerAutoConfiguration 声明 after StorageAutoConfiguration，
        // 且其 @Bean 带 OnBean(IStorage)：说明它看到了阶段一/阶段二已注册的 IStorage。
        using var container = app.Container;
        Assert.NotNull(container.ResolveOptional<StorageWatcher>());
    }

    [Fact]
    public void 条件不满足的自动配置被整体跳过()
    {
        var app = CreateBuilder().Build();

        using var container = app.Container;

        Assert.DoesNotContain(nameof(NeverAutoConfiguration), app.RegisteredBeanNames);
        Assert.Null(container.ResolveOptional<NeverMarker>());
        Assert.Contains(
            app.Diagnostics,
            d => d.Code == DiagnosticCodes.ConditionNotMatched
                && d.Source == typeof(NeverAutoConfiguration));
    }

    [Fact]
    public void 条件满足时自动配置被注册()
    {
        var app = CreateBuilder(null, ("never.enabled", "true")).Build();

        using var container = app.Container;

        Assert.Contains(nameof(NeverAutoConfiguration), app.RegisteredBeanNames);
        Assert.NotNull(container.ResolveOptional<NeverMarker>());
    }

    [Fact]
    public void 模块登记项在阶段一注册()
    {
        var app = CreateBuilder()
            .AddModule(new TestIocModule())
            .Build();

        using var container = app.Container;

        Assert.True(TestIocModule.ConfigureCount > 0);
        Assert.Equal("module", container.Resolve<ModuleProvidedService>().Source);
    }

    [Fact]
    public void 导入注册器被执执行()
    {
        var app = CreateBuilder().Build();

        using var container = app.Container;

        Assert.NotNull(container.ResolveOptional<RegistrarProvidedService>());
    }

    [Fact]
    public void 缺少后端时给出可操作错误()
    {
        var builder = new SharpBootBuilder()
            .Scan(typeof(SharpBootEngineTests).Assembly, SampleNamespace);

        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());

        Assert.Contains("UseBackend", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 缺少扫描范围时给出可操作错误()
    {
        var builder = new SharpBootBuilder()
            .UseBackend(activator => new AutofacContainerBackend(activator));

        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());

        Assert.Contains("Scan", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 排除自动配置后不再注册()
    {
        var app = CreateBuilder()
            .ExcludeAutoConfigurations(typeof(StorageAutoConfiguration))
            .Build();

        using var container = app.Container;

        // StorageAutoConfiguration 被排除，但它本来就不会产出（用户已定义）。
        // 验证的是排除本身不产生错误，且 StorageConsumer 仍按条件工作。
        Assert.Equal("user", container.Resolve<IStorage>().Source);
    }

    [Fact]
    public void 启动结果暴露注册数量与摘要()
    {
        var app = CreateBuilder().Build();

        Assert.NotEmpty(app.RegisteredBeanNames);
        Assert.Contains("beans", app.ToString(), StringComparison.Ordinal);

        // 测试程序集的清单里刻意留了无效条目，因此不能用 HasErrors 断言全局无错；
        // 这里改为断言本命名空间没有错误诊断。
        Assert.DoesNotContain(
            app.Diagnostics,
            d => d.Level == SharpBootDiagnosticLevel.Error
                && d.Source?.Namespace?.StartsWith(SampleNamespace, StringComparison.Ordinal) == true);
    }

    [Fact]
    public void 请求报告时返回带后端名的报告()
    {
        var app = CreateBuilder()
            .CollectReport()
            .Build();

        Assert.NotNull(app.Report);
        Assert.Equal("Autofac", app.Report!.BackendName);
        Assert.NotEmpty(app.Report.Registered);
    }

    [Fact]
    public void 条件跳过只在报告的已跳过一节出现()
    {
        var app = CreateBuilder()
            .CollectReport()
            .Build();

        var report = app.Report!;
        Assert.Contains(report.Skipped, entry => entry.Type == typeof(ConditionallySkippedComponent));
        Assert.DoesNotContain(report.Registered, entry => entry.Type == typeof(ConditionallySkippedComponent));
    }
}
