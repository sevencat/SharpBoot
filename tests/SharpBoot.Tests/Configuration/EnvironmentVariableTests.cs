using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// 环境变量三种模式：Never / Fallback / Override，以及 <c>[Value]</c> 的缺省值语义。
/// </summary>
public sealed class EnvironmentVariableTests
{
    private static EnvironmentConfigurationView FakeEnv(params (string Key, string? Value)[] pairs)
    {
        var map = pairs.ToDictionary(static p => p.Key, static p => p.Value, StringComparer.OrdinalIgnoreCase);
        return new EnvironmentConfigurationView(key => map.TryGetValue(key, out var value) ? value : null);
    }

    private static PlaceholderPropertyResolver Resolver(
        EnvironmentConfigurationView env,
        params (string Key, string? Value)[] config)
        => new(
            new InMemoryConfigurationView(
                config.ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal)),
            activeProfiles: [],
            environment: env);

    [Fact]
    public void Never模式完全不看环境变量()
    {
        var resolver = Resolver(FakeEnv(("APP_NAME", "from-env")));

        Assert.Throws<InjectionException>(
            () => resolver.Resolve("${app.name}", typeof(string), "Name", EnvironmentVariableMode.Never));
    }

    [Fact]
    public void Fallback模式配置优先()
    {
        var resolver = Resolver(
            FakeEnv(("APP_NAME", "from-env")),
            ("app.name", "from-config"));

        Assert.Equal(
            "from-config",
            resolver.Resolve("${app.name}", typeof(string), "Name", EnvironmentVariableMode.Fallback));
    }

    [Fact]
    public void Fallback模式配置缺失时回退到环境变量()
    {
        var resolver = Resolver(FakeEnv(("APP_NAME", "from-env")));

        Assert.Equal(
            "from-env",
            resolver.Resolve("${app.name}", typeof(string), "Name", EnvironmentVariableMode.Fallback));
    }

    [Fact]
    public void Override模式环境变量优先()
    {
        var resolver = Resolver(
            FakeEnv(("APP_NAME", "from-env")),
            ("app.name", "from-config"));

        Assert.Equal(
            "from-env",
            resolver.Resolve("${app.name}", typeof(string), "Name", EnvironmentVariableMode.Override));
    }

    [Fact]
    public void Override模式环境变量缺失时回退到配置()
    {
        var resolver = Resolver(FakeEnv(), ("app.name", "from-config"));

        Assert.Equal(
            "from-config",
            resolver.Resolve("${app.name}", typeof(string), "Name", EnvironmentVariableMode.Override));
    }

    [Fact]
    public void 环境变量名按标准规则转换()
    {
        Assert.Equal("APP_NAME", EnvironmentConfigurationView.Normalize("app.name"));
        Assert.Equal("APP_NAME", EnvironmentConfigurationView.Normalize("app:name"));
        Assert.Equal("SERVER_SSL_ENABLED", EnvironmentConfigurationView.Normalize("server.ssl.enabled"));
        Assert.Equal("MY_KEY_NAME", EnvironmentConfigurationView.Normalize("my-key-name"));
    }

    [Fact]
    public void 环境变量也支持原名直查()
    {
        var env = FakeEnv(("app.name", "direct"));

        Assert.Equal("direct", env.GetValue("app.name"));
        Assert.Null(env.GetValue("other"));
    }

    [Fact]
    public void 缺省值在无配置时生效()
    {
        var resolver = Resolver(FakeEnv());

        var value = resolver.Resolve(
            "${missing.key}", typeof(int), "Port", EnvironmentVariableMode.Fallback, defaultValue: 8080);

        Assert.Equal(8080, value);
    }

    [Fact]
    public void 忽略失败时返回null()
    {
        var resolver = Resolver(FakeEnv());

        var value = resolver.Resolve(
            "${missing.key}", typeof(string), "Name",
            EnvironmentVariableMode.Fallback,
            defaultValue: null,
            ignoreUnresolvable: true);

        Assert.Null(value);
    }

    [Fact]
    public void 既不忽略失败又无缺省值时抛异常并提示补救办法()
    {
        var resolver = Resolver(FakeEnv());

        var error = Assert.Throws<InjectionException>(() => resolver.Resolve(
            "${missing.key}", typeof(string), "Name", EnvironmentVariableMode.Fallback));

        Assert.Contains("DefaultValue", error.Message, StringComparison.Ordinal);
        Assert.Contains("IgnoreUnresolvablePlaceholders", error.Message, StringComparison.Ordinal);
    }
}
