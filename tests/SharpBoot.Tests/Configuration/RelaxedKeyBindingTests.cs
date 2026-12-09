using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Configuration.Microsoft;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// 配置键的宽松匹配：连字符 / 下划线 / 大小写三种写法互认（对齐 Spring relaxed binding）。
/// </summary>
/// <remarks>
/// 在**视图层**归一化，因此强类型绑定（<c>ConfigurationBinder</c>）与 <c>[Value]</c> 占位符
/// 都自动获得该能力，不需要各自实现一遍。
/// </remarks>
public sealed class RelaxedKeyBindingTests
{
    private static InMemoryConfigurationView View(params (string Key, string Value)[] pairs)
        => new(pairs.Select(static pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)));

    [Theory]
    [InlineData("retry-count")]
    [InlineData("retryCount")]
    [InlineData("RetryCount")]
    [InlineData("RETRY-COUNT")]
    [InlineData("retry_count")]
    public void 三种写法都能命中同一配置项(string query)
    {
        var view = View(("storage:retry-count", "5"));

        Assert.Equal("5", view.GetValue("storage:" + query));
    }

    [Fact]
    public void 配置写成驼峰也能被短横线查询命中()
    {
        var view = View(("storage:retryCount", "7"));

        Assert.Equal("7", view.GetValue("storage.retry-count"));
        Assert.Equal("7", view.GetValue("storage:retryCount"));
    }

    [Fact]
    public void 精确匹配优先于宽松匹配()
    {
        // 同时存在两种写法时，各自必须命中自己，不能串。
        var view = View(
            ("app:retry-count", "hyphen"),
            ("app:retryCount", "camel"));

        Assert.Equal("hyphen", view.GetValue("app:retry-count"));
        Assert.Equal("camel", view.GetValue("app:retryCount"));
    }

    [Fact]
    public void 层级分隔符不能被忽略()
    {
        // `:` 是层级分隔，app:name 与 appname 必须是两个不同的键。
        var view = View(
            ("app:name", "nested"),
            ("appname", "flat"));

        Assert.Equal("nested", view.GetValue("app:name"));
        Assert.Equal("flat", view.GetValue("appname"));
    }

    [Fact]
    public void 子节点枚举也做宽松匹配()
    {
        var view = View(("app:retry-count", "5"));

        // 父路径大小写不同也能找到子节点，且子节点名保持配置里的原始写法。
        Assert.Equal(["retry-count"], view.GetChildKeys("App"));

        // 逐段宽松：父路径写成驼峰，仍能找到下一层。
        var nested = View(("app:retry-policy:max-attempts", "3"));
        Assert.Equal(["max-attempts"], nested.GetChildKeys("app.retryPolicy"));
    }

    [Fact]
    public void 强类型绑定可用短横线配置()
    {
        var view = View(
            ("storage:root", "/var/data"),
            ("storage:retry-count", "5"),
            ("storage:max-connections", "20"));

        var options = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<RelaxedStorageOptions>(view, "storage");

        Assert.Equal("/var/data", options.Root);
        Assert.Equal(5, options.RetryCount);
        Assert.Equal(20, options.MaxConnections);
    }

    [Fact]
    public void 嵌套对象与集合也支持宽松键()
    {
        var view = View(
            ("net:primary:retry-count", "3"),
            ("net:endpoints:0:max-connections", "8"));

        var options = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<RelaxedNetOptions>(view, "net");

        Assert.NotNull(options.Primary);
        Assert.Equal(3, options.Primary!.RetryCount);
        Assert.NotNull(options.Endpoints);
        Assert.Single(options.Endpoints!);
        Assert.Equal(8, options.Endpoints![0].MaxConnections);
    }

    [Fact]
    public void 占位符解析也可用宽松键()
    {
        var view = View(("app:retry-count", "9"));
        var resolver = new PlaceholderPropertyResolver(view, environment: new EnvironmentConfigurationView(_ => null));

        Assert.Equal(9, resolver.Resolve("${app.retryCount}", typeof(int), "RetryCount"));
    }

    [Fact]
    public void Microsoft配置视图同样支持宽松键()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["storage:retry-count"] = "5",
                ["storage:root"] = "/data",
            })
            .Build();

        var view = new MicrosoftConfigurationView(configuration);

        Assert.Equal("5", view.GetValue("storage.retryCount"));
        Assert.Equal("5", view.GetValue("storage:RETRY_COUNT"));
        Assert.Equal(["retry-count", "root"], view.GetChildKeys("Storage").OrderBy(static k => k, StringComparer.Ordinal));

        var options = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<RelaxedStorageOptions>(view, "storage");
        Assert.Equal(5, options.RetryCount);
    }

    [Fact]
    public void DotEnv视图同样支持宽松键()
    {
        var view = DotEnvConfigurationView.Parse("""
            APP_NAME=booking
            APP_RETRY_COUNT=5
            """);

        Assert.Equal("booking", view.GetValue("app.name"));
        Assert.Equal("5", view.GetValue("app:retryCount"));
        Assert.Equal("5", view.GetValue("app.retry-count"));
    }

    [Fact]
    public void 宽松匹配不会命中结构不同的键()
    {
        var view = View(("app:retry-count:value", "nested"));

        // retry 是 retrycount 的前缀，但不是同一段，不应命中。
        Assert.Null(view.GetValue("app:retry"));
    }
}

/// <summary>被绑定的配置类型，属性用驼峰，配置用短横线。</summary>
public sealed class RelaxedStorageOptions
{
    /// <summary>根路径。</summary>
    public string? Root { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>最大连接数。</summary>
    public int MaxConnections { get; set; }
}

/// <summary>含嵌套对象与集合的配置类型。</summary>
public sealed class RelaxedNetOptions
{
    /// <summary>主端点。</summary>
    public RelaxedStorageOptions? Primary { get; set; }

    /// <summary>端点集合。</summary>
    public List<RelaxedStorageOptions>? Endpoints { get; set; }
}
