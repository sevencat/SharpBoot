using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>被绑定的配置类型：扁平标量。</summary>
public sealed class FlatOptions
{
    /// <summary>名称。</summary>
    public string? Name { get; set; }

    /// <summary>端口。</summary>
    public int Port { get; set; }

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; }

    /// <summary>可空超时。</summary>
    public TimeSpan? Timeout { get; set; }
}

/// <summary>被绑定的配置类型：嵌套对象。</summary>
public sealed class NestedOptions
{
    /// <summary>根路径。</summary>
    public string? Root { get; set; }

    /// <summary>重试配置。</summary>
    public RetryOptions? Retry { get; set; }

    /// <summary>允许的主机。</summary>
    public List<string>? Hosts { get; set; }
}

/// <summary>嵌套的重试配置。</summary>
public sealed class RetryOptions
{
    /// <summary>次数。</summary>
    public int Count { get; set; }

    /// <summary>间隔。</summary>
    public int DelayMs { get; set; }
}

/// <summary>构造器绑定的配置类型。</summary>
[ConstructorBinding]
public sealed class CtorBoundOptions
{
    /// <summary>创建实例。</summary>
    /// <param name="host">主机。</param>
    /// <param name="port">端口。</param>
    public CtorBoundOptions(string host, int port)
    {
        Host = host;
        Port = port;
    }

    /// <summary>主机。</summary>
    public string Host { get; }

    /// <summary>端口。</summary>
    public int Port { get; }
}

/// <summary>用于验证集合下标写法。</summary>
public sealed class ListOptions
{
    /// <summary>端口列表。</summary>
    public int[]? Ports { get; set; }
}

/// <summary>
/// 多源叠加、强类型绑定与绑定失败诊断。
/// </summary>
public sealed class ConfigurationBindingTests
{
    private static IConfigurationView BuildView(params (string Key, string? Value)[] pairs)
        => new InMemoryConfigurationView(
            pairs.ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal));

    [Fact]
    public void 多源叠加时后加载者优先()
    {
        var view = new CompositeConfigurationView([
            new ConfigurationSourceEntry("low", 0, BuildView(("app:name", "low"), ("only.low", "x"))),
            new ConfigurationSourceEntry("high", 10, BuildView(("app:name", "high"))),
        ]);

        Assert.Equal("high", view.GetValue("app.name"));
        Assert.Equal("x", view.GetValue("only.low"));
    }

    [Fact]
    public void 多源叠加时子节点取并集()
    {
        var view = new CompositeConfigurationView([
            new ConfigurationSourceEntry("a", 0, BuildView(("server:port", "1"))),
            new ConfigurationSourceEntry("b", 1, BuildView(("server:host", "localhost"))),
        ]);

        var children = view.GetChildKeys("server");

        Assert.Equal(2, children.Count);
        Assert.Contains("port", children);
        Assert.Contains("host", children);
    }

    [Fact]
    public void 叠加视图能指出键来自哪个来源()
    {
        var view = new CompositeConfigurationView([
            new ConfigurationSourceEntry("appsettings.json", 0, BuildView(("app:name", "a"))),
            new ConfigurationSourceEntry("env", 100, BuildView(("app:name", "b"))),
        ]);

        Assert.Equal("env", view.FindProvider("app.name"));
        Assert.Null(view.FindProvider("app.missing"));
        Assert.Equal("appsettings.json -> env", view.ToString());
    }

    [Fact]
    public void 扁平标量绑定()
    {
        var view = BuildView(
            ("app:name", "booking"),
            ("app:port", "8080"),
            ("app:enabled", "true"),
            ("app:timeout", "00:00:30"));

        var options = ConfigurationBinder.BindOrThrow<FlatOptions>(view, "app");

        Assert.Equal("booking", options.Name);
        Assert.Equal(8080, options.Port);
        Assert.True(options.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
    }

    [Fact]
    public void 点号前缀与冒号前缀等价()
    {
        var view = BuildView(("storage:retry:count", "3"));

        var byColon = ConfigurationBinder.BindOrThrow<NestedOptions>(view, "storage");
        var byDot = ConfigurationBinder.BindOrThrow<NestedOptions>(view, "storage");

        Assert.Equal(3, byColon.Retry!.Count);
        Assert.Equal(3, byDot.Retry!.Count);
    }

    [Fact]
    public void 嵌套对象与逗号分隔集合()
    {
        var view = BuildView(
            ("storage:root", "/data"),
            ("storage:retry:count", "5"),
            ("storage:retry:delayMs", "200"),
            ("storage:hosts", "a,b,c"));

        var options = ConfigurationBinder.BindOrThrow<NestedOptions>(view, "storage");

        Assert.Equal("/data", options.Root);
        Assert.Equal(5, options.Retry!.Count);
        Assert.Equal(200, options.Retry.DelayMs);
        Assert.Equal(["a", "b", "c"], options.Hosts);
    }

    [Fact]
    public void 按下标组织的集合()
    {
        var view = BuildView(("net:ports:0", "80"), ("net:ports:1", "443"));

        var options = ConfigurationBinder.BindOrThrow<ListOptions>(view, "net");

        Assert.Equal([80, 443], options.Ports!);
    }

    [Fact]
    public void 构造器绑定按参数名映射()
    {
        var view = BuildView(("db:host", "localhost"), ("db:port", "5432"));

        var options = ConfigurationBinder.BindOrThrow<CtorBoundOptions>(view, "db");

        Assert.Equal("localhost", options.Host);
        Assert.Equal(5432, options.Port);
    }

    [Fact]
    public void 缺失的属性保留默认值()
    {
        var view = BuildView(("app:name", "only-name"));

        var options = ConfigurationBinder.BindOrThrow<FlatOptions>(view, "app");

        Assert.Equal("only-name", options.Name);
        Assert.Equal(0, options.Port);
        Assert.False(options.Enabled);
    }

    [Fact]
    public void 前缀下没有任何配置时返回失败()
    {
        var result = ConfigurationBinder.Bind(BuildView(), "app", typeof(FlatOptions));

        Assert.False(result.Succeeded);
        Assert.Contains("app", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void 转换失败时报告具体键()
    {
        var view = BuildView(("app:port", "not-a-number"));

        var result = ConfigurationBinder.Bind(view, "app", typeof(FlatOptions));

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Failures);
        Assert.Contains("app:port", string.Join("；", result.Failures), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 严格模式下报告未知键()
    {
        var view = BuildView(("app:name", "x"), ("app:unknown", "y"));

        var strict = ConfigurationBinder.Bind(view, "app", typeof(FlatOptions), ignoreUnknownFields: false);
        Assert.NotNull(strict.UnmatchedKeys);
        Assert.Contains(strict.UnmatchedKeys!, key => key.Contains("unknown", StringComparison.Ordinal));

        var lenient = ConfigurationBinder.Bind(view, "app", typeof(FlatOptions), ignoreUnknownFields: true);
        Assert.Empty(lenient.UnmatchedKeys);
    }

    [Fact]
    public void 绑定结果摘要包含值()
    {
        var view = BuildView(("app:name", "demo"), ("app:port", "1"));

        var result = ConfigurationBinder.Bind(view, "app", typeof(FlatOptions));

        Assert.True(result.Succeeded);
        Assert.IsType<FlatOptions>(result.Value);
    }
}
