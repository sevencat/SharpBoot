using Microsoft.Extensions.Configuration;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Configuration.Microsoft;
using SharpBoot.Engine;
using SharpBoot.Tests.Configuration.DotEnvSamples;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// 把 <c>.env</c> 作为 <see cref="IConfiguration"/> 来源使用（<c>AddDotEnv</c>）。
/// </summary>
public sealed class DotEnvConfigurationBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sharpboot-dotenv-icfg-" + Guid.NewGuid().ToString("N"));
    private string EnvPath => Path.Combine(_root, ".env");

    /// <summary>创建临时目录。</summary>
    public DotEnvConfigurationBuilderTests() => Directory.CreateDirectory(_root);

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    private IConfiguration BuildEnv(params string[] lines)
    {
        File.WriteAllLines(EnvPath, lines);
        return new ConfigurationBuilder().AddDotEnv(EnvPath).Build();
    }

    [Fact]
    public void 环境变量风格的键折叠为层级键()
    {
        File.WriteAllText(EnvPath, "APP_NAME=booking\nAPP_PORT=8080\n");

        var configuration = new ConfigurationBuilder().AddDotEnv(EnvPath).Build();
        var view = configuration.AsSharpBootView();

        // IConfiguration 侧：层级键可直接读。
        Assert.Equal("booking", configuration["app:name"]);
        Assert.Equal("8080", configuration["app:port"]);

        // SharpBoot 侧：点号键与原始大写键都能命中。
        Assert.Equal("booking", view.GetValue("app.name"));
        Assert.Equal("booking", view.GetValue("APP_NAME"));

        // 子节点枚举按层级返回。
        Assert.Contains("name", view.GetChildKeys("app"));
        Assert.Contains("port", view.GetChildKeys("app"));
    }

    [Fact]
    public void 下划线与连字符的名字能宽松绑定()
    {
        File.WriteAllText(EnvPath, "APP_NAME=booking\nAPP_RETRY_COUNT=5\n");

        var configuration = new ConfigurationBuilder().AddDotEnv(EnvPath).Build();
        var result = SharpBoot.Configuration.ConfigurationBinder.Bind(
            configuration.AsSharpBootView(), "app", typeof(EnvOptions));

        Assert.Null(result.Error);
        var options = Assert.IsType<EnvOptions>(result.Value);
        Assert.Equal("booking", options.Name);
        Assert.Equal(5, options.RetryCount);
    }

    [Fact]
    public void 文件不存在时默认忽略()
    {
        var configuration = new ConfigurationBuilder().AddDotEnv(EnvPath).Build();

        Assert.Null(configuration["app:name"]);
        Assert.Equal(DotEnvConfigurationView.Empty.GetValue("x"), configuration.AsSharpBootView().GetValue("x"));
    }

    [Fact]
    public void 声明非可选时文件不存在会抛异常()
    {
        var error = Assert.Throws<FileNotFoundException>(
            () => new ConfigurationBuilder().AddDotEnv(EnvPath, optional: false).Build());

        Assert.Contains(".env", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 与其它来源按添加顺序覆盖()
    {
        File.WriteAllText(EnvPath, "APP_NAME=from-env\nAPP_PORT=8080\n");

        var envOverridesMemory = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["app:name"] = "from-memory" })
            .AddDotEnv(EnvPath)
            .Build();

        var memoryOverridesEnv = new ConfigurationBuilder()
            .AddDotEnv(EnvPath)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["app:name"] = "from-memory" })
            .Build();

        Assert.Equal("from-env", envOverridesMemory["app:name"]);
        Assert.Equal("from-memory", memoryOverridesEnv["app:name"]);
        Assert.Equal("8080", memoryOverridesEnv["app:port"]);
    }

    [Fact]
    public void 可直接交给SharpBootBuilder使用()
    {
        File.WriteAllLines(EnvPath, ["APP_NAME=booking", "APP_PORT=7001"]);

        var configuration = new ConfigurationBuilder().AddDotEnv(EnvPath).Build();

        using var app = new SharpBootBuilder()
            .Scan(typeof(EnvSettings).Assembly, "SharpBoot.Tests.Configuration.DotEnvSamples")
            .UseConfiguration(configuration.AsSharpBootView())
            .Build();

        var settings = app.Resolve<EnvSettings>();

        Assert.Equal("booking", settings.Name);
        Assert.Equal(7001, settings.Port);
    }

    /// <summary>绑定目标。</summary>
    public sealed class EnvOptions
    {
        /// <summary>名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>重试次数（对应 APP_RETRY_COUNT）。</summary>
        public int RetryCount { get; set; }
    }
}
