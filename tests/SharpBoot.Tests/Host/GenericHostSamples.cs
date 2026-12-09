using Microsoft.Extensions.Hosting;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Host;

/// <summary>宿主顺序记录。</summary>
public static class HostTrace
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

/// <summary>从容器解析出来的依赖，供 <see cref="TraceHostedService"/> 使用。</summary>
public interface IHostedDependency
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>依赖实现（走 SharpBoot 扫描）。</summary>
[Component]
public sealed class HostedDependency : IHostedDependency
{
    /// <inheritdoc />
    public string Id => "hosted-dep";
}

/// <summary>由宿主驱动的托管服务。</summary>
public sealed class TraceHostedService : IHostedService
{
    private readonly IHostedDependency _dependency;

    /// <summary>创建实例。</summary>
    /// <param name="dependency">从容器注入的依赖。</param>
    public TraceHostedService(IHostedDependency dependency)
    {
        _dependency = dependency;
        HostTrace.Add("HostedService.ctor");
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        HostTrace.Add($"HostedService.StartAsync(token={cancellationToken.CanBeCanceled})");
        HostTrace.Add($"HostedService.dep={_dependency.Id}");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        HostTrace.Add($"HostedService.StopAsync(token={cancellationToken.CanBeCanceled})");
        return Task.CompletedTask;
    }
}

/// <summary>观察应用生命周期的托管服务。</summary>
public sealed class LifetimeObserver : IHostedService
{
    private readonly IHostApplicationLifetime _lifetime;

    /// <summary>创建实例。</summary>
    /// <param name="lifetime">应用生命周期。</param>
    public LifetimeObserver(IHostApplicationLifetime lifetime) => _lifetime = lifetime;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _lifetime.ApplicationStarted.Register(() => HostTrace.Add("ApplicationStarted"));
        _lifetime.ApplicationStopping.Register(() => HostTrace.Add("ApplicationStopping"));
        _lifetime.ApplicationStopped.Register(() => HostTrace.Add("ApplicationStopped"));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>带销毁回调的单例，用于验证宿主关闭时的顺序。</summary>
[Component]
public sealed class HostLifetimeBean : IDisposable
{
    /// <summary>创建实例。</summary>
    public HostLifetimeBean() => HostTrace.Add("Bean.ctor");

    /// <summary>初始化回调。</summary>
    [PostConstruct]
    public void Init() => HostTrace.Add("Bean.PostConstruct");

    /// <summary>销毁回调。</summary>
    [PreDestroy]
    public void BeforeDestroy() => HostTrace.Add("Bean.PreDestroy");

    /// <inheritdoc />
    public void Dispose() => HostTrace.Add("Bean.Dispose");
}
