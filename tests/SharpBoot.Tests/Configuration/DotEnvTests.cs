using SharpBoot.Abstractions;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// <c>.env</c> 解析：注释、引号、<c>export</c> 前缀、变量引用与键名归一化。
/// </summary>
public sealed class DotEnvTests
{
    [Fact]
    public void 解析基本键值对并忽略注释与空行()
    {
        var view = DotEnvConfigurationView.Parse("""
            # 顶部注释
            APP_NAME=booking

            APP_PORT=8080
            """);

        Assert.Equal("booking", view.GetValue("APP_NAME"));
        Assert.Equal("8080", view.GetValue("APP_PORT"));
        Assert.Null(view.GetValue("MISSING"));
    }

    [Fact]
    public void 支持export前缀与行尾注释()
    {
        var view = DotEnvConfigurationView.Parse("""
            export APP_NAME=booking
            APP_MODE=prod # 行尾注释
            """);

        Assert.Equal("booking", view.GetValue("APP_NAME"));
        Assert.Equal("prod", view.GetValue("APP_MODE"));
    }

    [Fact]
    public void 单引号原样保留双引号处理转义()
    {
        var view = DotEnvConfigurationView.Parse("""
            RAW='a\nb'
            ESCAPED="a\nb"
            QUOTED="say \"hi\""
            """);

        Assert.Equal(@"a\nb", view.GetValue("RAW"));
        Assert.Equal("a\nb", view.GetValue("ESCAPED"));
        Assert.Equal("say \"hi\"", view.GetValue("QUOTED"));
    }

    [Fact]
    public void 值可引用先前定义的键且未定义者保持字面量()
    {
        var view = DotEnvConfigurationView.Parse("""
            BASE_URL=https://api.example.com
            FULL_URL=${BASE_URL}/v1
            KEEP=${NOT_DEFINED}
            """);

        Assert.Equal("https://api.example.com/v1", view.GetValue("FULL_URL"));
        Assert.Equal("${NOT_DEFINED}", view.GetValue("KEEP"));
    }

    [Fact]
    public void 环境变量风格的键能被配置键命中()
    {
        var view = DotEnvConfigurationView.Parse("APP_NAME=booking");

        // ${app.name} 走「app.name → APP_NAME」的标准转换，与 EnvironmentConfigurationView 一致。
        Assert.Equal("booking", view.GetValue("app.name"));
        Assert.Equal("booking", view.GetValue("app:name"));
    }

    [Fact]
    public void 点号键提供子节点()
    {
        var view = DotEnvConfigurationView.Parse("""
            app.name=booking
            app.port=8080
            """);

        Assert.Equal(["name", "port"], view.GetChildKeys("app"));
        Assert.Empty(view.GetChildKeys("missing"));
    }

    [Fact]
    public void 非法行被忽略而不是抛异常()
    {
        var view = DotEnvConfigurationView.Parse("""
            NO_EQUALS_HERE
            =novalue
            OK=1
            """);

        Assert.Equal("1", view.GetValue("OK"));
        Assert.Null(view.GetValue("NO_EQUALS_HERE"));
    }

    [Fact]
    public void 解析结果可作为配置源参与占位符解析()
    {
        var view = DotEnvConfigurationView.Parse("APP_NAME=from-dotenv");
        var resolver = new PlaceholderPropertyResolver(view, environment: new EnvironmentConfigurationView(_ => null));

        Assert.Equal("from-dotenv", resolver.Resolve("${app.name}", typeof(string), "Name"));
    }
}
