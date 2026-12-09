using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Engine;

namespace SharpBoot.Host;

/// <summary>
/// 把 SharpBoot 容器暴露为 <see cref="IServiceProvider"/>。
/// </summary>
/// <remarks>
/// <para>
/// 同时实现 <see cref="IServiceProviderIsService"/>、<see cref="ISupportRequiredService"/>
/// 与 <see cref="IKeyedServiceProvider"/>，这三个扩展点决定框架侧（Generic Host、ASP.NET Core）
/// 拿到的是「能力完整的」提供者，而不是只能做 Base 解析的残缺实现。
/// </para>
/// <para>
/// 解析语义对齐 MS.DI：
/// </para>
/// <list type="bullet">
/// <item>未注册类型返回 <see langword="null"/>；<c>GetRequiredService</c> 抛 <see cref="InvalidOperationException"/>。</item>
/// <item><c>IEnumerable&lt;T&gt;</c> 在没有注册时返回<b>空集合</b>而不是 <see langword="null"/>。</item>
/// <item>同类型多注册时 <c>GetService&lt;T&gt;()</c> 返回最后一个注册。</item>
/// </list>
/// </remarks>
public sealed class SharpBootServiceProvider :
    IServiceProvider,
    IKeyedServiceProvider,
    IServiceProviderIsService,
    ISupportRequiredService,
    IDisposable,
    IAsyncDisposable
{
    private readonly IContainer _container;
    private readonly SharpBootServiceIndex _index;
    private readonly SharpBootApplication? _application;
    private bool _disposed;

    /// <summary>创建根提供者。</summary>
    /// <param name="application">启动结果。</param>
    /// <param name="index">注册索引。</param>
    /// <param name="ownsApplication">为 <see langword="true"/> 时负责关闭整个应用。</param>
    internal SharpBootServiceProvider(
        SharpBootApplication application,
        SharpBootServiceIndex index,
        bool ownsApplication)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(index);

        _application = ownsApplication ? application : null;
        _container = application.Container;
        _index = index;
    }

    /// <summary>创建作用域级提供者。</summary>
    /// <param name="container">作用域内的容器视图。</param>
    /// <param name="index">注册索引。</param>
    /// <param name="ownsApplication">固定为 <see langword="false"/>；保留参数以统一构造路径。</param>
    internal SharpBootServiceProvider(IContainer container, SharpBootServiceIndex index, bool ownsApplication)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(index);

        _container = container;
        _index = index;
        _application = null;
        _ = ownsApplication;
    }

    /// <summary>底层 SharpBoot 容器，供高级场景直接使用。</summary>
    /// <remarks>宿主内部使用；应用代码应通过 <see cref="IServiceProvider"/> 解析，避免依赖具体实现。</remarks>
    internal IContainer Container => _container;

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (TryGetBuiltIn(serviceType, out var builtIn))
        {
            return builtIn;
        }

        // 集合语义必须先于「按类型解析」判断：IEnumerable<T> 本身没有注册。
        if (TryGetElementType(serviceType, out var elementType))
        {
            return BuildSequence(elementType);
        }

        // 同类型多注册时，单个解析返回**最后一个**注册（对齐 MS.DI）。
        // 实现为「取集合末项」而不是注册一个专用名称键：后者会让容器多出一次注册，
        // 使 IEnumerable<T> 出现重复项（DryIoc 的集合包装器会收带 key 的注册）。
        if (_index.TryGetLastName(serviceType, out _))
        {
            var all = _container.ResolveAll(serviceType);
            return all.Count == 0 ? null : all[^1];
        }

        // 索引里有就直接按类型解析；索引里没有也仍要问容器一次——
        // SharpBoot 扫描得到的 [Component] 不在 IServiceCollection 里，只存在于容器。
        // 少了这次兜底，宿主项目中「注解组件」与「AddScoped 注册」就无法共存。
        return _container.ResolveOptional(ServiceKey.Of(serviceType));
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">类型未注册。</exception>
    public object GetRequiredService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return GetService(serviceType) ?? throw new InvalidOperationException(
            $"没有为类型 '{serviceType}' 注册服务。"
            + "请在 IServiceCollection 上添加注册，或改用 GetService 允许返回 null。");
    }

    /// <inheritdoc />
    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceKey is null)
        {
            return GetService(serviceType);
        }

        if (serviceKey is string name && _index.IsKeyedService(serviceType, name))
        {
            return _container.ResolveOptional(ServiceKey.Of(serviceType, name));
        }

        return null;
    }

    /// <inheritdoc />
    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return GetKeyedService(serviceType, serviceKey) ?? throw new InvalidOperationException(
            $"没有为类型 '{serviceType}'（键 '{serviceKey}'）注册服务。");
    }

    /// <inheritdoc />
    public bool IsService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (IsBuiltIn(serviceType))
        {
            return true;
        }

        // 先用索引回答（不实例化任何对象），索引答不上再问容器——
        // 后者能覆盖 SharpBoot 扫描得到的 [Component]。
        if (_index.IsService(serviceType) || _container.IsRegistered(ServiceKey.Of(serviceType)))
        {
            return true;
        }

        // 开放泛型注册（例如 IConnectionListenerFactory<T> 的闭合类型）：
        // 索引里只有定义，容器按定义注册，直接查闭合类型会漏。
        return serviceType.IsConstructedGenericType
            && _index.IsService(serviceType.GetGenericTypeDefinition());
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // 只有根提供者负责关闭：作用域级提供者的容器由作用域对象负责释放。
        _application?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_application is not null)
        {
            await _application.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>创建一个子作用域。</summary>
    /// <returns>作用域包装。</returns>
    internal SharpBootServiceScope CreateScope()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new SharpBootServiceScope(_container.CreateScope(), _index);
    }

    private bool TryGetBuiltIn(Type serviceType, out object? instance)
    {
        if (serviceType == typeof(IServiceProvider) || serviceType == typeof(IServiceProviderIsService))
        {
            instance = this;
            return true;
        }

        if (serviceType == typeof(ISupportRequiredService))
        {
            instance = this;
            return true;
        }

        if (serviceType == typeof(IServiceScopeFactory))
        {
            instance = new ScopeFactory(this);
            return true;
        }

        instance = null;
        return false;
    }

    private static bool IsBuiltIn(Type serviceType)
        => serviceType == typeof(IServiceProvider)
            || serviceType == typeof(IServiceProviderIsService)
            || serviceType == typeof(ISupportRequiredService)
            || serviceType == typeof(IServiceScopeFactory);

    /// <summary>判断是否为「集合形状」，并取出元素类型。</summary>
    private static bool TryGetElementType(Type serviceType, out Type elementType)
    {
        if (serviceType.IsArray)
        {
            elementType = serviceType.GetElementType()!;
            return true;
        }

        if (serviceType.IsConstructedGenericType
            && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            elementType = serviceType.GetGenericArguments()[0];
            return true;
        }

        elementType = null!;
        return false;
    }

    /// <summary>按 MS.DI 语义构造集合：没有注册时返回空集合。</summary>
    /// <remarks>
    /// 直接问容器，不走索引：索引只覆盖 <see cref="IServiceCollection"/>，
    /// 而集合里也可能含 SharpBoot 扫描得到的 <c>[Component]</c>。
    /// </remarks>
    private Array BuildSequence(Type elementType)
    {
        var all = _container.ResolveAll(elementType);

        var array = Array.CreateInstance(elementType, all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            array.SetValue(all[i], i);
        }

        return array;
    }

    /// <summary><see cref="IServiceScopeFactory"/> 的实现：每次创建新的子作用域。</summary>
    private sealed class ScopeFactory : IServiceScopeFactory
    {
        private readonly SharpBootServiceProvider _provider;

        internal ScopeFactory(SharpBootServiceProvider provider) => _provider = provider;

        // 显式写全名：SharpBoot.Abstractions 也有一个同名的 IServiceScope，两个都在 using 里。
        public Microsoft.Extensions.DependencyInjection.IServiceScope CreateScope()
            => _provider.CreateScope();
    }
}
