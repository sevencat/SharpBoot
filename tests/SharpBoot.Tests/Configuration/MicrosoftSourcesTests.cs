using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Configuration.Microsoft;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// 文件与内嵌资源加载：临时文件、Optional 语义、优先级与内嵌 JSON。
/// </summary>
public sealed class MicrosoftSourcesTests : IDisposable
{
    private readonly string _tempDirectory;

    public MicrosoftSourcesTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "sharpboot-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private string WriteJson(string name, string content)
    {
        var path = Path.Combine(_tempDirectory, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void 加载磁盘JSON文件()
    {
        WriteJson("appsettings.json", /*lang=json*/ """
            { "app": { "name": "demo", "port": 8080 } }
            """);

        var view = MicrosoftConfigurationSources.LoadFile(_tempDirectory, "appsettings.json");

        Assert.NotNull(view);
        Assert.Equal("demo", view.GetValue("app.name"));
        Assert.Equal("8080", view.GetValue("app:port"));
    }

    [Fact]
    public void 文件不存在时返回null()
    {
        Assert.Null(MicrosoftConfigurationSources.LoadFile(_tempDirectory, "missing.json"));
    }

    [Fact]
    public void 注册常用来源后按声明加载文件()
    {
        WriteJson("appsettings.json", /*lang=json*/ """{ "app": { "name": "file-value" } }""");
        WriteJson("override.json", /*lang=json*/ """{ "app": { "name": "override-value" } }""");

        var resolver = new PropertySourceResolver()
            .AddMicrosoftSources(_tempDirectory);

        var (view, sources) = resolver.Resolve([
            new PropertySourceAttribute("appsettings.json"),
            new PropertySourceAttribute("override.json"),
        ]);

        Assert.Equal(2, sources.Count);
        Assert.Equal("override-value", view.GetValue("app.name"));
    }

    [Fact]
    public void 可选来源缺失时跳过并只保留存在的()
    {
        WriteJson("appsettings.json", /*lang=json*/ """{ "app": { "name": "only" } }""");

        var resolver = new PropertySourceResolver().AddMicrosoftSources(_tempDirectory);

        var (view, sources) = resolver.Resolve([
            new PropertySourceAttribute("appsettings.json"),
            new PropertySourceAttribute("appsettings.prod.json") { Optional = true },
        ]);

        Assert.Single(sources);
        Assert.Equal("only", view.GetValue("app.name"));
        Assert.DoesNotContain(resolver.Diagnostics, d => d.Level == SharpBootDiagnosticLevel.Error);
    }

    [Fact]
    public void 必需来源缺失时产生错误诊断()
    {
        var resolver = new PropertySourceResolver().AddMicrosoftSources(_tempDirectory);

        resolver.Resolve([new PropertySourceAttribute("must-exist.json")]);

        Assert.Contains(resolver.Diagnostics, d => d.Code == DiagnosticCodes.PropertySourceUnavailable);
    }

    [Fact]
    public void 环境变量来源接入后可用()
    {
        var variable = "SHARPBOOT_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, "from-env");

        try
        {
            var resolver = new PropertySourceResolver().AddMicrosoftSources(_tempDirectory);
            var (view, _) = resolver.Resolve([new PropertySourceAttribute("env")]);

            Assert.Equal("from-env", view.GetValue(variable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public void 命令行来源接入后可用()
    {
        var resolver = new PropertySourceResolver()
            .AddMicrosoftSources(_tempDirectory, args: ["--app:name=from-cli", "--app:port=9000"]);

        var (view, _) = resolver.Resolve([new PropertySourceAttribute("commandline")]);

        Assert.Equal("from-cli", view.GetValue("app:name"));
        Assert.Equal("9000", view.GetValue("app:port"));
    }

    [Fact]
    public void 内嵌资源可按资源名加载()
    {
        var view = MicrosoftConfigurationSources.LoadEmbedded(
            typeof(MicrosoftSourcesTests).Assembly,
            "embedded-config.json");

        Assert.NotNull(view);
        Assert.Equal("from-embedded", view.GetValue("embedded.name"));
        Assert.Equal("3", view.GetValue("embedded.retry.count"));
    }

    [Fact]
    public void 内嵌资源不存在时返回null()
    {
        Assert.Null(MicrosoftConfigurationSources.LoadEmbedded(
            typeof(MicrosoftSourcesTests).Assembly,
            "no-such-resource.json"));
    }

    [Fact]
    public void Embedded标志会改写成embedded前缀()
    {
        WriteJson("unused.json", /*lang=json*/ """{ "a": "b" }""");

        var resolver = new PropertySourceResolver().AddMicrosoftSources(_tempDirectory);
        var (_, sources) = resolver.Resolve([
            new PropertySourceAttribute("no-such-resource.json") { Embedded = true, Optional = true },
        ]);

        Assert.Empty(sources);
    }

    [Fact]
    public void Build一次性返回视图来源与诊断()
    {
        WriteJson("appsettings.json", /*lang=json*/ """{ "app": { "name": "built" } }""");

        var (view, sources, diagnostics) = MicrosoftConfigurationSources.Build(
            [new PropertySourceAttribute("appsettings.json")],
            _tempDirectory);

        Assert.Equal("built", view.GetValue("app.name"));
        Assert.Single(sources);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void 文件变更后重新加载生效()
    {
        var path = WriteJson("reload.json", /*lang=json*/ """{ "app": { "name": "before" } }""");

        var view = MicrosoftConfigurationSources.LoadFile(_tempDirectory, "reload.json", reloadOnChange: true);
        Assert.NotNull(view);
        Assert.Equal("before", view.GetValue("app.name"));

        // 加时间戳，确保文件系统能观察到变更。
        File.WriteAllText(path, /*lang=json*/ """{ "app": { "name": "after" } }""");

        // FileSystemWatcher 是异步的，给它一点时间；失败不视为实现错误，只验证能力存在。
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && view.GetValue("app.name") != "after")
        {
            Thread.Sleep(50);
        }

        Assert.Equal("after", view.GetValue("app.name"));
    }
}
