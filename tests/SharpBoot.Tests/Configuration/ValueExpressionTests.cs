using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Expressions;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// <c>[Value]</c> 表达式与占位符的组合：先替换 <c>${}</c>，再求值 <c>#{}</c>。
/// </summary>
public sealed class ValueExpressionTests
{
    private static PlaceholderPropertyResolver CreateResolver(bool withEngine = true)
    {
        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app:port"] = "8080",
            ["app:name"] = "demo",
            ["app:ratio"] = "1.5",
        });

        return new PlaceholderPropertyResolver(
            view,
            activeProfiles: [],
            environment: new EnvironmentConfigurationView(_ => null),
            expressions: withEngine ? new DefaultExpressionEngine() : null);
    }

    [Fact]
    public void 单一表达式返回强类型值()
    {
        var resolver = CreateResolver();

        Assert.Equal(5, resolver.Resolve("#{2 + 3}", typeof(int), "Sum"));
        Assert.Equal(true, resolver.Resolve("#{1 < 2}", typeof(bool), "Flag"));
    }

    [Fact]
    public void 表达式里可引用配置占位符()
    {
        var resolver = CreateResolver();

        // 先 ${} 替换成 8080，再求值 8080 + 1。
        Assert.Equal(8081, resolver.Resolve("#{${app.port} + 1}", typeof(int), "Port"));
    }

    [Fact]
    public void 混合文本拼接为字符串()
    {
        var resolver = CreateResolver();

        Assert.Equal("n=5", resolver.Resolve("n=#{2 + 3}", typeof(string), "Label"));

        // 占位符先被替换（8080），再参与表达式运算（+1），最后与文本拼接。
        Assert.Equal(
            "demo-8081",
            resolver.Resolve("${app.name}-#{${app.port} + 1}", typeof(string), "Label"));
    }

    [Fact]
    public void 字符串配置值参与表达式需要加引号()
    {
        var resolver = CreateResolver();

        // #{demo} 会被当成「根对象上的 demo 标识符」而不是字符串，
        // 因此字符串值要写在单引号里——这与 SpEL 一致。
        Assert.Equal(
            "demo!",
            resolver.Resolve("#{'${app.name}' + '!'}", typeof(string), "Label"));
    }

    [Fact]
    public void 表达式结果按目标类型转换()
    {
        var resolver = CreateResolver();

        Assert.Equal(3, resolver.Resolve("#{1 + 2}", typeof(int), "Value"));
        Assert.Equal(3L, resolver.Resolve("#{1 + 2}", typeof(long), "Value"));
        Assert.Equal("3", resolver.Resolve("#{1 + 2}", typeof(string), "Value"));
    }

    [Fact]
    public void 没有表达式引擎时给出明确错误()
    {
        var resolver = CreateResolver(withEngine: false);

        var error = Assert.Throws<InjectionException>(
            () => resolver.Resolve("#{2 + 3}", typeof(int), "Sum"));

        Assert.Contains("IExpressionEngine", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 表达式语法错误被包装为注入异常()
    {
        var resolver = CreateResolver();

        var error = Assert.Throws<InjectionException>(
            () => resolver.Resolve("#{2 +}", typeof(int), "Bad"));

        Assert.Contains("求值失败", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 纯占位符不受表达式影响()
    {
        var resolver = CreateResolver();

        Assert.Equal(8080, resolver.Resolve("${app.port}", typeof(int), "Port"));
        Assert.Equal("demo", resolver.Resolve("${app.name}", typeof(string), "Name"));
    }

    [Fact]
    public void 表达式可用集合聚合()
    {
        var resolver = CreateResolver();

        Assert.Equal(3, resolver.Resolve("#{{1, 2, 3}.count()}", typeof(int), "Count"));
    }

    [Fact]
    public void 冒号是默认值分隔符而非路径分隔符()
    {
        var resolver = CreateResolver();

        // 点号才是推荐的路径写法。
        Assert.Equal("demo", resolver.Resolve("${app.name}", typeof(string), "Name"));

        // 写成冒号路径时：键变成 "app"（取不到值）、默认值 "name"，
        // 而 "app:name" 恰好是真实键 —— 这几乎必然是笔误，因此直接报错而不是静默注入 "name"。
        var error = Assert.Throws<InjectionException>(
            () => resolver.Resolve("${app:name}", typeof(string), "Name"));

        Assert.Contains("默认值分隔符", error.Message, StringComparison.Ordinal);
        Assert.Contains("app.name", error.Message, StringComparison.Ordinal);   // 给出正确写法
    }

    [Fact]
    public void 合法默认值不会因为同名分组节点而报错()
    {
        var resolver = CreateResolver();

        // "app" 确实是分组节点，但 "app:unknown" 不是真实键，因此默认值照常生效。
        Assert.Equal(
            "unknown",
            resolver.Resolve("${app:unknown}", typeof(string), "Name"));
    }

    [Fact]
    public void 冒号默认值在键存在时不生效()
    {
        var resolver = CreateResolver();

        // 键存在 → 用配置值，忽略默认值。
        Assert.Equal(8080, resolver.Resolve("${app.port:9999}", typeof(int), "Port"));
    }
}
