using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Configuration.Microsoft;
using Microsoft.Extensions.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// 配置抽象：内存实现、Microsoft 适配器，以及「适配层位于宿主包内」的架构守卫。
/// </summary>
public sealed class ConfigurationViewTests
{
    [Fact]
    public void 配置适配层位于宿主包内()
    {
        // 门面保持零 NuGet 依赖：Microsoft.Extensions.Configuration 的桥接放在宿主包，
        // 因此断言它与 IConfigurationView 不同程序集、与 SharpBootContainerBuilder 同程序集
        // （见 docs/decisions.md §6.1）。
        Assert.NotSame(
            typeof(IConfigurationView).Assembly,
            typeof(MicrosoftConfigurationView).Assembly);
        Assert.Same(
            typeof(SharpBoot.Host.SharpBootContainerBuilder).Assembly,
            typeof(MicrosoftConfigurationView).Assembly);
        Assert.Same(
            typeof(SharpBoot.Host.SharpBootContainerBuilder).Assembly,
            typeof(DotEnvConfigurationBuilderExtensions).Assembly);
    }

    [Fact]
    public void 点与冒号与双下划线指向同一配置项()
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app:name"] = "demo",
        });

        Assert.Equal("demo", view.GetValue("app.name"));
        Assert.Equal("demo", view.GetValue("app:name"));
        Assert.Equal("demo", view.GetValue("app__name"));
        Assert.Equal("demo", view.GetValue("APP.NAME"));
    }

    [Fact]
    public void 子节点枚举只返回直接子级()
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["server:port"] = "8080",
            ["server:ssl:enabled"] = "true",
            ["app:name"] = "demo",
        });

        var children = view.GetChildKeys(string.Empty);

        Assert.Equal(2, children.Count);
        Assert.Contains("server", children);
        Assert.Contains("app", children);
        Assert.Equal(["port", "ssl"], view.GetChildKeys("server"));
    }

    [Fact]
    public void 分组节点没有值但存在()
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["server:port"] = "8080",
        });

        Assert.Null(view.GetValue("server"));
        Assert.True(view.Exists("server"));
        Assert.True(view.Exists("server.port"));
        Assert.False(view.Exists("server.host"));
    }

    [Fact]
    public void 叶子枚举返回相对路径()
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["storage:root"] = "/data",
            ["storage:retry:count"] = "3",
            ["other"] = "x",
        });

        var leaves = view.GetLeaves("storage");

        Assert.Equal(2, leaves.Count);
        Assert.Contains(leaves, pair => pair.Key == "root" && pair.Value == "/data");
        Assert.Contains(leaves, pair => pair.Key == "retry:count" && pair.Value == "3");
    }

    [Fact]
    public void TryGetValue按规则转换()
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app:port"] = "8080",
            ["app:bad"] = "abc",
        });

        Assert.True(view.TryGetValue<int>("app.port", out var port));
        Assert.Equal(8080, port);

        Assert.False(view.TryGetValue<int>("app.bad", out _));
        Assert.False(view.TryGetValue<int>("app.missing", out _));
    }

    [Fact]
    public void Microsoft适配器让点号键读到冒号配置()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["app:name"] = "demo",
                ["storage:retry:count"] = "3",
            })
            .Build();

        var view = configuration.AsSharpBootView();

        Assert.Equal("demo", view.GetValue("app.name"));
        Assert.Equal("3", view.GetValue("storage.retry.count"));
        Assert.Equal(["retry"], view.GetChildKeys("storage"));
        Assert.True(view.Exists("storage"));
        Assert.False(view.Exists("storage.missing"));
    }

    [Fact]
    public void Microsoft适配器的叶子枚举与绑定期望一致()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["storage:root"] = "/data",
                ["storage:retry:count"] = "3",
            })
            .Build();

        var leaves = configuration.AsSharpBootView().GetLeaves("storage");

        Assert.Contains(leaves, pair => pair.Key == "root");
        Assert.Contains(leaves, pair => pair.Key == "retry:count");
    }

    [Fact]
    public void 占位符解析可直接使用Microsoft配置()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["app:port"] = "9090",
            })
            .Build();

        var resolver = new PlaceholderPropertyResolver(configuration.AsSharpBootView());

        // Spring 风格的点号占位符读 .NET 风格的冒号配置。
        Assert.Equal(9090, resolver.Resolve("${app.port}", typeof(int), "Port"));
    }

    [Fact]
    public void 空视图一切皆不存在()
    {
        var view = InMemoryConfigurationView.Empty;

        Assert.Null(view.GetValue("any"));
        Assert.Empty(view.GetChildKeys(string.Empty));
        Assert.False(view.Exists("any"));
    }
}
