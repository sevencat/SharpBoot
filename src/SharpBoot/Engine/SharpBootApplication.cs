using SharpBoot.Abstractions;
using SharpBoot.Metadata;

namespace SharpBoot.Engine;

/// <summary>
/// 引擎启动结果，同时负责关闭时的资源释放。
/// </summary>
/// <remarks>
/// 释放顺序：先执行各单例的 <c>[PreDestroy]</c> 与 <c>DestroyMethod</c>（逆序），
/// 再释放容器。这样回调执行时依赖还在，符合直觉。
/// </remarks>
public sealed class SharpBootApplication : IDisposable, IAsyncDisposable
{
    private readonly Action? _shutdown;
    private bool _disposed;

    internal SharpBootApplication(
        IContainer container,
        IReadOnlyList<SharpBootDiagnostic> diagnostics,
        RegistrationReport? report,
        IReadOnlyList<string> registeredBeanNames,
        Action? shutdown = null)
    {
        Container = container;
        Diagnostics = diagnostics;
        Report = report;
        RegisteredBeanNames = registeredBeanNames;
        _shutdown = shutdown;
    }

    /// <summary>构建完成的容器。</summary>
    public IContainer Container { get; }

    /// <summary>启动期诊断。</summary>
    public IReadOnlyList<SharpBootDiagnostic> Diagnostics { get; }

    /// <summary>完整装配报告；未开启收集时为 <see langword="null"/>。</summary>
    public RegistrationReport? Report { get; }

    /// <summary>已注册的 Bean 名，按注册顺序。</summary>
    public IReadOnlyList<string> RegisteredBeanNames { get; }

    /// <summary>是否存在错误级诊断。</summary>
    public bool HasErrors => Diagnostics.Any(static d => d.Level == SharpBootDiagnosticLevel.Error);

    /// <summary>按类型解析服务。</summary>
    /// <typeparam name="T">服务类型。</typeparam>
    /// <returns>实例。</returns>
    public T Resolve<T>() => Container.Resolve<T>();

    /// <summary>按类型与名称解析服务。</summary>
    /// <typeparam name="T">服务类型。</typeparam>
    /// <param name="name">Bean 名称。</param>
    /// <returns>实例。</returns>
    public T Resolve<T>(string name) => Container.Resolve<T>(name);

    /// <summary>执行销毁回调并释放容器。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdown?.Invoke();
        Container.Dispose();
    }

    /// <summary>执行销毁回调并异步释放容器。</summary>
    /// <returns>异步完成标记。</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdown?.Invoke();
        await Container.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>返回便于日志使用的摘要。</summary>
    /// <returns>形如 <c>37 beans, 4 auto-configurations, 0 errors</c> 的文本。</returns>
    public override string ToString()
        => $"{RegisteredBeanNames.Count} beans, "
            + $"{Report?.AutoConfigurations.Count ?? 0} auto-configurations, "
            + $"{Diagnostics.Count(static d => d.Level == SharpBootDiagnosticLevel.Error)} errors";
}
