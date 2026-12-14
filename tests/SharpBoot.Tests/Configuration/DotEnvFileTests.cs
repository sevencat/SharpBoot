using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Tests.Configuration;

/// <summary>
/// <c>.env</c> 文件加载与作为配置源的接入。
/// </summary>
/// <remarks>
/// 用临时目录里的真实文件验证，而不是只测内存文本：读取与路径解析是最容易出错的一环。
/// </remarks>
public sealed class DotEnvFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sharpboot-env-" + Guid.NewGuid().ToString("N"));

    /// <summary>创建临时目录。</summary>
    public DotEnvFileTests() => Directory.CreateDirectory(_root);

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

    [Fact]
    public void 从磁盘文件加载()
    {
        var path = Path.Combine(_root, ".env");
        File.WriteAllText(path, "APP_NAME=file-booking\nAPP_PORT=9000\n");

        var view = DotEnvConfigurationView.Load(path);

        Assert.NotNull(view);
        Assert.Equal("file-booking", view!.GetValue("APP_NAME"));
        Assert.Equal("9000", view.GetValue("APP_PORT"));
    }

    [Fact]
    public void 文件不存在时返回null()
    {
        Assert.Null(DotEnvConfigurationView.Load(Path.Combine(_root, "missing.env")));
    }

    [Fact]
    public void 可与其它来源一起叠加()
    {
        File.WriteAllText(Path.Combine(_root, ".env"), "APP_NAME=from-env\nAPP_PORT=9000\n");

        var env = DotEnvConfigurationView.Load(Path.Combine(_root, ".env"));
        Assert.NotNull(env);

        // .env 在低位，内存视图在高端覆盖同名键。
        var merged = new CompositeConfigurationView(
        [
            new ConfigurationSourceEntry(".env", 0, env!),
            new ConfigurationSourceEntry("in-memory", 1, new InMemoryConfigurationView(
                new Dictionary<string, string?> { ["app:name"] = "from-memory" })),
        ]);

        Assert.Equal("from-memory", merged.GetValue("app.name"));
        Assert.Equal("9000", merged.GetValue("app.port"));
    }
}
