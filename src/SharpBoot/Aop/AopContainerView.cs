using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 容器视图装饰器：在解析边界上织入切面代理。
/// </summary>
/// <remarks>
/// <para>
/// 只做转发 + 织入，不改变任何解析语义：判断「是否注册」「有几个注册」直接问被装饰的容器。
/// 放在容器层而不是后端里的理由：两个后端共享同一份织入逻辑，后端继续对 AOP 一无所知。
/// </para>
/// <para>
/// 注入路径不经过这里（后端用自己的视图），因此注入侧由
/// <see cref="AspectWeaver"/> 在激活器里单独调用；代理按目标实例记忆化，两条路径拿到同一个代理。
/// </para>
/// </remarks>
internal sealed class AopContainerView : IContainer
{
    private readonly IContainer _inner;
    private readonly AspectWeaver _weaver;

    internal AopContainerView(IContainer inner, AspectWeaver weaver)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(weaver);

        _inner = inner;
        _weaver = weaver;
    }

    /// <inheritdoc />
    public object Resolve(ServiceKey key)
    {
        var instance = _inner.Resolve(key);
        return _weaver.Weave(key.ServiceType, instance);
    }

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
    {
        var instance = _inner.ResolveOptional(key);
        return instance is null ? null : _weaver.Weave(key.ServiceType, instance);
    }

    /// <inheritdoc />
    /// <remarks>按名解析时不知道服务类型，跳过织入：调用方拿到的语义与「不做类代理」一致。</remarks>
    public object? ResolveOptionalByName(string name) => _inner.ResolveOptionalByName(name);

    /// <inheritdoc />
    public IReadOnlyList<object> ResolveAll(Type serviceType)
    {
        var all = _inner.ResolveAll(serviceType);

        // 未启用 AOP 时原样返回：WeaveAll 会为「无需织入」也复制一份数组，
        // 而集合解析在注入热路径上，多一次复制没有必要。
        return all.Count == 0 || !_weaver.IsEnabled ? all : _weaver.WeaveAll(serviceType, all);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        var named = _inner.ResolveAllNamed(serviceType);
        if (named.Count == 0)
        {
            return named;
        }

        // 按名映射与集合注入一样要织入：调用方拿到的应当是代理而非裸实例。
        var result = new Dictionary<string, object>(named.Count, StringComparer.Ordinal);
        foreach (var pair in named)
        {
            result[pair.Key] = _weaver.Weave(serviceType, pair.Value);
        }

        return result;
    }

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key) => _inner.IsRegistered(key);

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType) => _inner.CountRegistrations(serviceType);

    /// <inheritdoc />
    public IServiceScope CreateScope()
    {
        var scope = _inner.CreateScope();
        return new AopServiceScope(scope, _weaver);
    }

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}

/// <summary>子作用域装饰器：作用域内的解析同样织入。</summary>
internal sealed class AopServiceScope : IServiceScope
{
    private readonly IServiceScope _inner;
    private readonly AopContainerView _view;

    internal AopServiceScope(IServiceScope inner, AspectWeaver weaver)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(weaver);

        _inner = inner;
        _view = new AopContainerView(inner.Services, weaver);
    }

    /// <inheritdoc />
    public IContainer Services => _view;

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}
