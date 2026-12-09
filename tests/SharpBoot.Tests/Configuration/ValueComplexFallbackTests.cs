using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>复杂对象绑定的失败路径。</summary>
public sealed class ValueComplexFallbackTests
{
    private static PlaceholderPropertyResolver Create(Dictionary<string, string?> values)
        => new(
            new InMemoryConfigurationView(values),
            environment: new EnvironmentConfigurationView(_ => null));

    [Fact]
    public void 配置节缺失时按DefaultValue返回()
    {
        var resolver = Create([]);
        var fallback = new EndpointOptions { Host = "fallback", Port = 1 };

        var value = resolver.Resolve(
            "${net.primary}",
            typeof(EndpointOptions),
            "Primary",
            EnvironmentVariableMode.Never,
            fallback);

        Assert.Same(fallback, value);
    }

    [Fact]
    public void 配置节缺失且声明忽略时返回null()
    {
        var resolver = Create([]);

        var value = resolver.Resolve(
            "${net.primary}",
            typeof(EndpointOptions),
            "Primary",
            EnvironmentVariableMode.Never,
            defaultValue: null,
            ignoreUnresolvable: true);

        Assert.Null(value);
    }

    [Fact]
    public void 配置节缺失且未声明忽略时抛异常并提示缺省值()
    {
        var resolver = Create([]);

        var error = Assert.Throws<InjectionException>(() => resolver.Resolve(
            "${net.primary}",
            typeof(EndpointOptions),
            "Primary",
            EnvironmentVariableMode.Never));

        Assert.Contains("DefaultValue", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 绑定值转换失败时抛出诊断友好的异常()
    {
        var resolver = Create(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["net:primary:port"] = "not-a-number",
        });

        var error = Assert.Throws<InjectionException>(() => resolver.Resolve(
            "${net.primary}",
            typeof(EndpointOptions),
            "Primary",
            EnvironmentVariableMode.Never));

        Assert.Contains("EndpointOptions", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 非字符串键的字典给出明确失败原因()
    {
        var resolver = Create(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["net:named:1:host"] = "a",
        });

        var error = Assert.Throws<InjectionException>(() => resolver.Resolve(
            "${net.named}",
            typeof(Dictionary<int, EndpointOptions>),
            "Named",
            EnvironmentVariableMode.Never));

        Assert.Contains("字符串键", error.Message, StringComparison.Ordinal);
    }
}
