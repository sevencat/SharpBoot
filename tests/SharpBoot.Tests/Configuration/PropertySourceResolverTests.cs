using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// <c>[PropertySource]</c> 的解析与加载：来源选择、顺序叠加、Optional 与错误诊断。
/// </summary>
public sealed class PropertySourceResolverTests
{
    private static IConfigurationView View(params (string Key, string? Value)[] pairs)
        => new InMemoryConfigurationView(
            pairs.ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal));

    [Fact]
    public void 按DeclaredPath选择加载方式()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("appsettings.json", _ => View(("app:name", "from-file")));

        var (view, sources) = resolver.Resolve([new PropertySourceAttribute("appsettings.json")]);

        Assert.Equal("from-file", view.GetValue("app.name"));
        Assert.Single(sources);
        Assert.Equal("appsettings.json", sources[0].Name);
    }

    [Fact]
    public void 未命中特定标识时使用默认处理器()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("*", path => View(("loaded", path)));

        var (view, _) = resolver.Resolve([new PropertySourceAttribute("custom.config")]);

        Assert.Equal("custom.config", view.GetValue("loaded"));
    }

    [Fact]
    public void 显式Order决定叠加顺序()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("low", _ => View(("key", "low")));
        resolver.AddProvider("high", _ => View(("key", "high")));

        var (view, sources) = resolver.Resolve([
            new PropertySourceAttribute("high") { Order = 10 },
            new PropertySourceAttribute("low") { Order = 0 },
        ]);

        Assert.Equal("high", view.GetValue("key"));
        Assert.Equal("low", sources[0].Name);
        Assert.Equal("high", sources[1].Name);
    }

    [Fact]
    public void 未声明Order时按声明顺序后者优先()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("first", _ => View(("key", "first")));
        resolver.AddProvider("second", _ => View(("key", "second")));

        var (view, _) = resolver.Resolve([
            new PropertySourceAttribute("first"),
            new PropertySourceAttribute("second"),
        ]);

        Assert.Equal("second", view.GetValue("key"));
    }

    [Fact]
    public void Optional来源缺失时静默跳过()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("appsettings.json", _ => View(("app:name", "x")));

        var (view, sources) = resolver.Resolve([
            new PropertySourceAttribute("appsettings.json"),
            new PropertySourceAttribute("missing.json") { Optional = true },
        ]);

        Assert.Single(sources);
        Assert.Equal("appsettings.json", sources[0].Name);
        Assert.Equal("x", view.GetValue("app.name"));
        Assert.Contains(resolver.Diagnostics, d => d.Level == SharpBootDiagnosticLevel.Information);
    }

    [Fact]
    public void 非Optional来源缺失时报错误诊断()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("appsettings.json", _ => View());

        var (_, sources) = resolver.Resolve([new PropertySourceAttribute("missing.json")]);

        Assert.Empty(sources);
        Assert.Contains(resolver.Diagnostics, d => d.Code == DiagnosticCodes.PropertySourceUnavailable);
        Assert.Contains(resolver.Diagnostics, d => d.Level == SharpBootDiagnosticLevel.Error);
    }

    [Fact]
    public void 加载抛异常时转为诊断而不崩溃()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("bad", _ => throw new FormatException("格式错误"));

        var (view, sources) = resolver.Resolve([new PropertySourceAttribute("bad")], View(("fallback", "1")));

        Assert.Empty(sources);
        Assert.Equal("1", view.GetValue("fallback"));
        Assert.Contains(resolver.Diagnostics, d => d.Message.Contains("格式错误", StringComparison.Ordinal));
    }

    [Fact]
    public void 没有任何来源时返回兜底视图()
    {
        var resolver = new PropertySourceResolver();
        var fallback = View(("a", "b"));

        var (view, sources) = resolver.Resolve([], fallback);

        Assert.Empty(sources);
        Assert.Same(fallback, view);
    }

    [Fact]
    public void 没有任何来源且无兜底时返回空视图()
    {
        var resolver = new PropertySourceResolver();

        var (view, sources) = resolver.Resolve([]);

        Assert.Empty(sources);
        Assert.Null(view.GetValue("anything"));
    }

    [Fact]
    public void 诊断错误消息列出已注册的加载方式()
    {
        var resolver = new PropertySourceResolver();
        resolver.AddProvider("json", _ => View());
        resolver.AddProvider("yaml", _ => View());

        resolver.Resolve([new PropertySourceAttribute("unknown")]);

        var error = resolver.Diagnostics.Single(d => d.Level == SharpBootDiagnosticLevel.Error);
        Assert.Contains("json", error.Message, StringComparison.Ordinal);
        Assert.Contains("yaml", error.Message, StringComparison.Ordinal);
    }
}
