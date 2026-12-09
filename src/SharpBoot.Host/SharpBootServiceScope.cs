using Microsoft.Extensions.DependencyInjection;

namespace SharpBoot.Host;

/// <summary>
/// 把 SharpBoot 的作用域包装成 MS.DI 的 <see cref="IServiceScope"/>。
/// </summary>
/// <remarks>
/// 释放作用域会释放该作用域托管的实例（<see cref="Abstractions.BeanLifetime.Scoped"/> 与可释放原型），
/// 与 MS.DI 的行为一致；根容器不受影响。
/// </remarks>
internal sealed class SharpBootServiceScope : IServiceScope, IAsyncDisposable
{
    private readonly Abstractions.IServiceScope _scope;
    private readonly SharpBootServiceProvider _provider;
    private bool _disposed;

    internal SharpBootServiceScope(Abstractions.IServiceScope scope, SharpBootServiceIndex index)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(index);

        _scope = scope;
        _provider = new SharpBootServiceProvider(scope.Services, index, ownsApplication: false);
    }

    /// <inheritdoc />
    public IServiceProvider ServiceProvider => _provider;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scope.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _scope.DisposeAsync().ConfigureAwait(false);
    }
}
