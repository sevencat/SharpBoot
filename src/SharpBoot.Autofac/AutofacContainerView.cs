using Autofac;
using Autofac.Core;
using SharpBoot.Abstractions;
using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.Autofac;

/// <summary>
/// 基于 Autofac 生命周期作用域的容器视图。
/// </summary>
/// <remarks>
/// 本类型与其它后端类型一样对门面不可见：发布时 Autofac 会被 ILRepack 内部化，
/// 因此这里可以自由使用 <c>Autofac.*</c>。
/// </remarks>
internal sealed class AutofacContainerView : IContainer
{
    private readonly ILifetimeScope _scope;
    private readonly bool _ownsScope;

    internal AutofacContainerView(ILifetimeScope scope, bool ownsScope)
    {
        _scope = scope;
        _ownsScope = ownsScope;
    }

    /// <inheritdoc />
    /// <exception cref="ActivationException">创建失败；已从容器异常中解包出引擎异常。</exception>
    /// <exception cref="CircularDependencyException">存在循环依赖。</exception>
    public object Resolve(ServiceKey key)
    {
        try
        {
            return key.Name is null
                ? _scope.Resolve(key.ServiceType)
                : _scope.ResolveKeyed(key.Name, key.ServiceType);
        }
        catch (DependencyResolutionException ex)
        {
            var activation = UnwrapActivation(ex);
            if (activation is not null)
            {
                throw activation;
            }

            // Autofac 的循环检测在激活管道内触发，早于引擎的帧栈检测，因此需要翻译。
            if (IsCircularDependency(ex))
            {
                throw new CircularDependencyException(
                    $"检测到循环依赖（{key}）。本框架不支持循环依赖，"
                    + "请改用 [Lazy]、ObjectFactory<T> 或重构依赖方向。", ex);
            }

            throw;
        }
    }

    /// <summary>
    /// 从容器异常链中找出引擎抛出的激活异常，使调用方只需处理 SharpBoot 的异常族。
    /// </summary>
    /// <param name="exception">容器异常。</param>
    /// <returns>找到的激活异常；没有则返回 <see langword="null"/>。</returns>
    private static ActivationException? UnwrapActivation(Exception exception)
    {
        for (var current = exception.InnerException; current is not null; current = current.InnerException)
        {
            if (current is ActivationException activation)
            {
                return activation;
            }
        }

        return null;
    }

    /// <summary>判断 Autofac 异常是否为循环依赖。</summary>
    /// <param name="exception">容器异常。</param>
    /// <returns>是循环依赖返回 <see langword="true"/>。</returns>
    private static bool IsCircularDependency(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("attempted to create another instance of itself", StringComparison.Ordinal)
                || current.Message.Contains("circular", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
    {
        if (key.Name is null)
        {
            return _scope.TryResolve(key.ServiceType, out var instance) ? instance : null;
        }

        return _scope.TryResolveKeyed(key.Name, key.ServiceType, out var keyed) ? keyed : null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Autofac 没有「只按名字查找」的公开 API，因此遍历已登记的注册，
    /// 取第一个提供了该名称键的服务类型再解析。名称键在注册期已按类型展开，
    /// 所以这里能得到确定的匹配。
    /// </remarks>
    public object? ResolveOptionalByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (var registration in _scope.ComponentRegistry.Registrations)
        {
            foreach (var service in registration.Services)
            {
                if (service is KeyedService keyed
                    && string.Equals(keyed.ServiceKey as string, name, StringComparison.Ordinal))
                {
                    return _scope.TryResolveKeyed(name, keyed.ServiceType, out var instance)
                        ? instance
                        : null;
                }
            }
        }

        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 通过闭合 <c>IEnumerable&lt;T&gt;</c> 取全部注册，顺序由 Autofac 按注册顺序保证。
    /// </remarks>
    public IReadOnlyList<object> ResolveAll(Type serviceType)
    {
        var enumerableType = typeof(IEnumerable<>).MakeGenericType(serviceType);
        if (!_scope.TryResolve(enumerableType, out var value))
        {
            return [];
        }

        if (value is IEnumerable<object> typed)
        {
            return [.. typed];
        }

        if (value is System.Collections.IEnumerable untyped)
        {
            var buffer = new List<object>();
            foreach (var item in untyped)
            {
                if (item is not null)
                {
                    buffer.Add(item);
                }
            }

            return buffer;
        }

        return [];
    }

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key)
        => key.Name is null
            ? _scope.IsRegistered(key.ServiceType)
            : _scope.IsRegisteredWithKey(key.Name, key.ServiceType);

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        var enumerableType = typeof(IEnumerable<>).MakeGenericType(serviceType);
        if (!_scope.TryResolve(enumerableType, out var value))
        {
            return 0;
        }

        if (value is System.Collections.ICollection collection)
        {
            return collection.Count;
        }

        if (value is System.Collections.IEnumerable enumerable)
        {
            var count = 0;
            foreach (var _ in enumerable)
            {
                count++;
            }

            return count;
        }

        return 0;
    }

    /// <inheritdoc />
    public IServiceScope CreateScope()
        => new AutofacServiceScope(_scope.BeginLifetimeScope());

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsScope)
        {
            _scope.Dispose();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_ownsScope)
        {
            await _scope.DisposeAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Autofac 子作用域包装。
/// </summary>
internal sealed class AutofacServiceScope : IServiceScope
{
    private readonly ILifetimeScope _scope;
    private readonly AutofacContainerView _view;

    internal AutofacServiceScope(ILifetimeScope scope)
    {
        _scope = scope;
        _view = new AutofacContainerView(scope, ownsScope: false);
    }

    /// <inheritdoc />
    public IContainer Services => _view;

    /// <inheritdoc />
    public void Dispose() => _scope.Dispose();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _scope.DisposeAsync().ConfigureAwait(false);
}
