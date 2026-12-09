using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Host;

/// <summary>Web 请求追踪。</summary>
public static class WebTrace
{
    private static readonly List<string> Items = [];

    /// <summary>追加记录。</summary>
    /// <param name="item">内容。</param>
    public static void Add(string item)
    {
        lock (Items)
        {
            Items.Add(item);
        }
    }

    /// <summary>取快照。</summary>
    /// <returns>记录列表。</returns>
    public static IReadOnlyList<string> Snapshot()
    {
        lock (Items)
        {
            return [.. Items];
        }
    }

    /// <summary>清空。</summary>
    public static void Reset()
    {
        lock (Items)
        {
            Items.Clear();
        }
    }
}

/// <summary>由 SharpBoot 扫描得到的服务。</summary>
public interface IWebDependency
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>扫描组件实现。</summary>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class WebDependency : IWebDependency
{
    /// <summary>创建实例。</summary>
    public WebDependency() => WebTrace.Add("dep.ctor");

    /// <inheritdoc />
    public string Id => "web-dep";

    /// <summary>实例标识，用于验证「每请求一个」。</summary>
    public Guid InstanceId { get; } = Guid.NewGuid();
}

/// <summary>通过 AddScoped 注册的请求级服务。</summary>
public sealed class RequestScoped : IDisposable
{
    /// <summary>创建实例。</summary>
    public RequestScoped() => WebTrace.Add("scoped.ctor");

    /// <summary>实例标识。</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <inheritdoc />
    public void Dispose() => WebTrace.Add("scoped.dispose");
}

/// <summary>控制器：验证构造器注入与请求作用域。</summary>
[ApiController]
[Route("api/[controller]")]
public sealed class ProbeController : ControllerBase
{
    private readonly IWebDependency _dependency;
    private readonly RequestScoped _scoped;

    /// <summary>创建实例。</summary>
    /// <param name="dependency">扫描来的依赖。</param>
    /// <param name="scoped">请求级服务。</param>
    public ProbeController(IWebDependency dependency, RequestScoped scoped)
    {
        _dependency = dependency;
        _scoped = scoped;
    }

    /// <summary>返回依赖信息。</summary>
    /// <returns>文本。</returns>
    [HttpGet]
    public string Get() => $"{_dependency.Id}:{_scoped.Id:N}";
}

/// <summary>注入到控制器动作的依赖，验证由容器解析。</summary>
public sealed class ActionDependency
{
    /// <summary>标识。</summary>
    public string Id => "action-dep";
}

/// <summary>多注册：用于验证 <c>IEnumerable&lt;T&gt;</c> 收集。</summary>
public interface IWebPlugin
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>插件一。</summary>
public sealed class PluginA : IWebPlugin
{
    /// <inheritdoc />
    public string Id => "a";
}

/// <summary>插件二。</summary>
public sealed class PluginB : IWebPlugin
{
    /// <inheritdoc />
    public string Id => "b";
}

/// <summary>收集全部插件的服务。</summary>
public sealed class PluginRegistry
{
    /// <summary>创建实例。</summary>
    /// <param name="plugins">全部插件。</param>
    public PluginRegistry(IEnumerable<IWebPlugin> plugins) => Plugins = [.. plugins];

    /// <summary>插件列表。</summary>
    public IReadOnlyList<IWebPlugin> Plugins { get; }
}
