using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Configuration.Microsoft;

namespace SharpBoot.Tests.Configuration;

/// <summary>数组元素类型。</summary>
public sealed class ArrayEndpoint
{
    /// <summary>主机。</summary>
    public string? Host { get; set; }

    /// <summary>端口。</summary>
    public int Port { get; set; }
}

/// <summary>
/// JSON **数组**写法与「按下标对象」写法在绑定上等价。
/// </summary>
/// <remarks>
/// <para>
/// JSON 数组会被 Microsoft 配置提供者展平成 <c>:0</c>、<c>:1</c> 这样的子节点，
/// 因此与手写 <c>{"0": ...}</c> 的对象在视图层完全一样，绑定器只需认「下标子节点」这一种形态。
/// </para>
/// <para>
/// 覆盖：标量数组、对象数组、嵌套数组（<c>int[][]</c>）、只读接口声明。
/// </para>
/// </remarks>
public sealed class JsonArrayBindingTests
{
    private const string Json = """
    {
      "net": {
        "tags": ["alpha", "beta"],
        "ports": [8080, 8081],
        "endpoints": [
          { "host": "a.example.com", "port": 7001 },
          { "host": "b.example.com", "port": 7002 }
        ],
        "matrix": [[1, 2], [3, 4]],
        "tagged": { "0": "x", "1": "y" }
      }
    }
    """;

    private static IConfigurationView BuildView()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Json)))
            .Build();

        return configuration.AsSharpBootView();
    }

    [Fact]
    public void JSON数组与按下标对象都被展平为下标子节点()
    {
        var view = BuildView();

        // 数组本身没有叶子值，只有子节点 0、1。
        Assert.Null(view.GetValue("net.tags"));
        Assert.Equal(["0", "1"], view.GetChildKeys("net.tags").OrderBy(static k => k, StringComparer.Ordinal));
        Assert.Equal("alpha", view.GetValue("net.tags.0"));

        // 手写的按下标对象形态完全一样。
        Assert.Equal("x", view.GetValue("net.tagged.0"));
    }

    [Fact]
    public void 标量数组绑定到列表()
    {
        var view = BuildView();

        Assert.Equal(["alpha", "beta"], SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<List<string>>(view, "net.tags"));
        Assert.Equal([8080, 8081], SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<List<int>>(view, "net.ports"));
        Assert.Equal(["x", "y"], SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<List<string>>(view, "net.tagged"));
    }

    [Fact]
    public void 对象数组绑定到列表()
    {
        var view = BuildView();

        var endpoints = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<List<ArrayEndpoint>>(view, "net.endpoints");

        Assert.Equal(2, endpoints.Count);
        Assert.Equal("a.example.com", endpoints[0].Host);
        Assert.Equal(7001, endpoints[0].Port);
        Assert.Equal("b.example.com", endpoints[1].Host);
    }

    [Fact]
    public void 嵌套数组绑定到二维数组()
    {
        var view = BuildView();

        var matrix = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<int[][]>(view, "net.matrix");

        Assert.Equal(2, matrix.Length);
        Assert.Equal([1, 2], matrix[0]);
        Assert.Equal([3, 4], matrix[1]);
    }

    [Fact]
    public void 只读接口声明同样可用()
    {
        var view = BuildView();

        var tags = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<IReadOnlyList<string>>(view, "net.tags");
        var endpoints = SharpBoot.Configuration.ConfigurationBinder.BindOrThrow<IReadOnlyList<ArrayEndpoint>>(view, "net.endpoints");

        Assert.Equal(["alpha", "beta"], tags);
        Assert.Equal(2, endpoints.Count);
    }
}
