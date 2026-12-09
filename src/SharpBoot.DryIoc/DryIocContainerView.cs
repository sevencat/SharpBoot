using SharpBoot.Abstractions;

// namespace 是 SharpBoot.DryIoc，会遮蔽根级的 DryIoc 命名空间，
// 因此凡是要用 DryIoc 的类型都必须靠这个 using 显式导入。
using DryIoc;

using IContainer = SharpBoot.Abstractions.IContainer;

namespace SharpBoot.DryIoc;

/// <summary>
/// 基于 DryIoc 作用域的容器视图。
/// </summary>
/// <remarks>
/// 与 Autofac 后端一样，本类型不出现在公开 API 中：DryIoc 的源码以
/// 「public 类型已为 internal」的形式内嵌，外部无法引用到它的任何类型。
/// </remarks>
internal sealed class DryIocContainerView : IContainer
{
    private readonly IResolverContext _context;
    private readonly DryIocRegistryIndex _index;
    private readonly bool _ownsContext;
    private readonly Action? _releaseSingletons;

    internal DryIocContainerView(
        IResolverContext context,
        DryIocRegistryIndex index,
        bool ownsContext,
        Action? releaseSingletons = null)
    {
        _context = context;
        _index = index;
        _ownsContext = ownsContext;
        _releaseSingletons = releaseSingletons;
    }

    /// <inheritdoc />
    /// <exception cref="ActivationException">创建失败；已从容器异常中解包出引擎异常。</exception>
    public object Resolve(ServiceKey key)
    {
        // DryIoc 的集合包装器会把命名注册一并收进来，而 Autofac 只收无名注册。
        // 统一改走 ResolveAll，两个后端在直接解析集合形状时结果一致。
        // 显式登记过 IEnumerable<T> 服务时仍走容器，避免挡住用户的注册。
        if (key.Name is null && !_index.Contains(key) && TryGetSequenceElement(key.ServiceType, out var elementType))
        {
            return CreateSequence(elementType);
        }

        if (IsUnregisteredArray(key))
        {
            return CreateSequence(key.ServiceType.GetElementType()!);
        }

        try
        {
            return _context.Resolve(key.ServiceType, key.Name, IfUnresolved.Throw);
        }
        catch (ContainerException ex)
        {
            var activation = UnwrapActivation(ex);
            throw activation ?? TranslateContainerException(key, ex);
        }
    }

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
    {
        if (key.Name is null && !_index.Contains(key) && TryGetSequenceElement(key.ServiceType, out var elementType))
        {
            return CreateSequence(elementType);
        }

        if (IsUnregisteredArray(key))
        {
            return CreateSequence(key.ServiceType.GetElementType()!);
        }

        try
        {
            return _context.Resolve(key.ServiceType, key.Name, IfUnresolved.ReturnDefault);
        }
        catch (ContainerException ex)
        {
            var activation = UnwrapActivation(ex);
            if (activation is not null)
            {
                throw activation;
            }

            return null;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// DryIoc 没有「只按名称查找」的公开 API，因此注册期维护了一张
    /// 「名称 → 服务类型」索引，这里先查索引再按 keyed 解析。
    /// </remarks>
    public object? ResolveOptionalByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!_index.NameToType.TryGetValue(name, out var serviceType))
        {
            return null;
        }

        try
        {
            return _context.Resolve(serviceType, name, IfUnresolved.ReturnDefault);
        }
        catch (ContainerException ex) when (UnwrapActivation(ex) is null)
        {
            return null;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// 不用 <c>ResolveMany</c> 或 <c>IEnumerable&lt;T&gt;</c> 包装器：它们都会把带名称的注册
    /// 一并收进来（同一实现既有无名键又有名称键，结果会翻倍），而 Autofac 的集合解析
    /// 只收无名注册。改为按注册期分配的集合键逐项解析，语义与 Autofac 一致。
    /// </remarks>
    public IReadOnlyList<object> ResolveAll(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        var keys = _index.CollectionKeys(serviceType);
        if (keys.Count == 0)
        {
            return [];
        }

        // 实例槽类型：内部标记键挂在它上面，因此 IEnumerable<T> 不会被辅助键污染。
        var slotType = typeof(InstanceSlot<>).MakeGenericType(serviceType);

        var items = new List<object>(keys.Count);
        foreach (var key in keys)
        {
            // 逐项防御：宿主注册的框架服务里有些在特定环境下无法构造
            // （例如 JsonConsoleFormatter 需要非空 writer options）。
            // 集合语义是「能用的都给你」，一项失败不应让整个集合解析失败。
            try
            {
                var item = _context.Resolve(slotType, key, IfUnresolved.ReturnDefault);
                if (item is not null)
                {
                    items.Add(item);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 跳过无法构造的项（可能是 ContainerException，也可能是引擎抛出的
                // ActivationException / InjectionException）。
            }
        }

        return items;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var name in _index.Names(serviceType))
        {
            var instance = _context.Resolve(serviceType, name, IfUnresolved.ReturnDefault);
            if (instance is not null)
            {
                result[name] = instance;
            }
        }

        return result;
    }

    /// <summary>判断类型是否为 <c>IEnumerable&lt;T&gt;</c>，并取出元素类型。</summary>
    private static bool TryGetSequenceElement(Type type, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Type? elementType)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IEnumerable<>))
        {
            elementType = type.GetGenericArguments()[0];
            return true;
        }

        elementType = null;
        return false;
    }

    /// <summary>判断是否为「未显式登记的一维数组」。</summary>
    /// <remarks>
    /// 显式登记的数组服务（例如 <c>[Bean] IService[] Create()</c>）必须走容器；
    /// 只有 DryIoc 自动展开的数组才需要按无名注册重建，否则会多出命名注册与集合键的副本。
    /// </remarks>
    private bool IsUnregisteredArray(ServiceKey key)
        => key.Name is null && key.ServiceType.IsSZArray && !_index.Contains(key);

    /// <summary>按无名注册构造 <c>T[]</c>；数组同时满足 <c>IEnumerable&lt;T&gt;</c>。</summary>
    private object CreateSequence(Type elementType)
    {
        var items = ResolveAll(elementType);
        var array = Array.CreateInstance(elementType, items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            array.SetValue(items[i], i);
        }

        return array;
    }

    /// <inheritdoc />
    /// <remarks>查注册索引，不接触容器：避免为了判断「是否注册」而实例化任何对象。</remarks>
    public bool IsRegistered(ServiceKey key) => _index.Contains(key);

    /// <inheritdoc />
    /// <remarks>同样查索引。<c>ResolveMany</c> 会创建实例，不能用来统计。</remarks>
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return _index.Count(serviceType);
    }

    /// <inheritdoc />
    public IServiceScope CreateScope()
        => new DryIocServiceScope(_context.OpenScope(), _index);

    /// <inheritdoc />
    /// <remarks>
    /// 释放顺序：先让 DryIoc 走完作用域/容器释放（触发 <c>[PreDestroy]</c> 与作用域级
    /// <see cref="ScopedReleaseHandle"/>），再由 <see cref="_releaseSingletons"/> 清空单例缓存
    /// 并 dispose 单例实例——顺序不能反，回调里可能还要用资源。
    /// </remarks>
    public void Dispose()
    {
        if (_ownsContext)
        {
            try
            {
                _context.Dispose();
            }
            finally
            {
                _releaseSingletons?.Invoke();
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_ownsContext)
        {
            try
            {
                await _context.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _releaseSingletons?.Invoke();
            }
        }
    }

    /// <summary>
    /// 从容器异常链中找出引擎抛出的激活异常，使调用方只需处理 SharpBoot 的异常族。
    /// </summary>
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

    /// <summary>把 DryIoc 的异常翻译成我们的异常族。</summary>
    internal static Exception TranslateContainerException(ServiceKey key, ContainerException exception)
    {
        // DryIoc 用错误码而不是消息文本来标识失败原因，按码判断比匹配消息稳。
        if (exception.Error == Error.RecursiveDependencyDetected)
        {
            return new CircularDependencyException(
                $"检测到循环依赖（{key}）。本框架不支持循环依赖，"
                + "请改用 [Lazy]、ObjectFactory<T> 或重构依赖方向。", exception);
        }

        // 本后端的注册一律用 Reuse.Transient（实例缓存由 DryIocInstanceStore 负责），
        // 开放泛型用 ScopedOrSingleton，正常情况下不会出现「没有当前作用域」。
        // 若仍出现，说明注册路径与预期不符，这里翻译成可读的引擎异常而不是漏出容器类型。
        if (exception.Error == Error.NoCurrentScope)
        {
            return new InjectionException(
                $"{key.ServiceType.Name} 需要作用域才能解析，但当前上下文没有作用域。"
                + "这是框架内部的注册错误，请反馈该类型与解析路径。",
                exception);
        }

        return exception;
    }
}

/// <summary>
/// DryIoc 子作用域包装。
/// </summary>
internal sealed class DryIocServiceScope : IServiceScope
{
    private readonly IResolverContext _context;
    private readonly DryIocContainerView _view;

    internal DryIocServiceScope(IResolverContext context, DryIocRegistryIndex index)
    {
        _context = context;
        _view = new DryIocContainerView(context, index, ownsContext: false);
    }

    /// <inheritdoc />
    public IContainer Services => _view;

    /// <inheritdoc />
    public void Dispose() => _context.Dispose();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _context.DisposeAsync().ConfigureAwait(false);
}
