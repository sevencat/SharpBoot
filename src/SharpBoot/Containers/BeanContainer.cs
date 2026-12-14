using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 原生后端的容器视图：一个视图对应一个作用域（根容器也是作用域）。
/// </summary>
/// <remarks>
/// <para>
/// 与两个第三方后端不同，这里没有「容器自己的缓存语义」需要对齐：实例由
/// <see cref="ScopeState"/> 与 <see cref="ContainerSharedState"/> 缓存，
/// 闭包、释放顺序、根作用域语义全部由本框架定义，因此行为完全可预测。
/// </para>
/// <para>
/// 生命周期：<c>Singleton</c> 落在共享状态；<c>Scoped</c> 落在所属作用域（根容器即根作用域）；
/// <c>Prototype</c> 不缓存、也不由容器释放。
/// </para>
/// </remarks>
internal sealed class BeanContainer : IContainer
{
    private readonly ContainerSharedState _shared;
    private readonly ScopeState _scope;
    private IServiceScope? _scopeView;
    private bool _disposed;

    internal BeanContainer(ContainerSharedState shared, ScopeState scope)
    {
        _shared = shared;
        _scope = scope;
    }

    /// <summary>回填本视图对应的作用域包装，供激活上下文暴露 <see cref="IActivationContext.Scope"/>。</summary>
    /// <param name="scope">作用域包装。</param>
    internal void AttachScope(IServiceScope scope) => _scopeView = scope;

    /// <inheritdoc />
    /// <exception cref="InjectionException">服务未注册。</exception>
    /// <exception cref="ActivationException">创建失败。</exception>
    public object Resolve(ServiceKey key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (TryResolveCollection(key.ServiceType, out var collection))
        {
            return collection;
        }

        var registration = _shared.Registry.Find(key)
            ?? throw new InjectionException(
                $"服务 {key} 未注册，无法解析。请确认该类型被扫描到，或在 IocModule 里显式登记。");

        return GetOrCreate(registration, key.ServiceType);
    }

    /// <inheritdoc />
    public object? ResolveOptional(ServiceKey key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (TryResolveCollection(key.ServiceType, out var collection))
        {
            return collection;
        }

        var registration = _shared.Registry.Find(key);
        return registration is null ? null : GetOrCreate(registration, key.ServiceType);
    }

    /// <inheritdoc />
    public object? ResolveOptionalByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var key = _shared.Registry.FindKeyByName(name);
        return key is null ? null : ResolveOptional(key.Value);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 逐项防御：一项创建失败不影响其余项，这与引擎侧 <c>CreateSequence</c> 的
    /// 「能用的都给你」一致——宿主会注册大量在特定环境下无法构造的框架服务。
    /// </remarks>
    public IReadOnlyList<object> ResolveAll(Type serviceType)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var registrations = _shared.Registry.UnnamedOf(serviceType);
        var result = new List<object>(registrations.Count);
        foreach (var registration in registrations)
        {
            try
            {
                result.Add(GetOrCreate(registration, serviceType));
            }
            catch (Exception)
            {
                // 跳过无法创建的项。
            }
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var key in _shared.Registry.NamedOf(serviceType))
        {
            if (key.Name is null)
            {
                continue;
            }

            var instance = ResolveOptional(key);
            if (instance is not null)
            {
                result[key.Name] = instance;
            }
        }

        return result;
    }

    /// <inheritdoc />
    public bool IsRegistered(ServiceKey key) => _shared.Registry.IsRegistered(key);

    /// <inheritdoc />
    public int CountRegistrations(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return _shared.Registry.CountUnnamed(serviceType);
    }

    /// <inheritdoc />
    public IServiceScope CreateScope()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var state = new ScopeState { Parent = _scope };
        var container = new BeanContainer(_shared, state);
        var scope = new BeanContainerScope(container);
        container.AttachScope(scope);
        return scope;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 根容器释放时先回收单例、再回收根作用域上的 Scoped 实例：单例可能依赖根作用域的
    /// Scoped，依赖方应当先销毁。子作用域释放只影响自己。
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_scope.Parent is null)
        {
            _shared.ReleaseSingletons();
        }

        _scope.Release(_shared.Releaser);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 同步释放：异步资源应由 <c>[PreDestroy]</c> 回调负责，与 <see cref="ScopeState"/> 的策略一致。
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 处理集合形态：<c>IEnumerable&lt;T&gt;</c> 与 <c>T[]</c>。
    /// </summary>
    /// <param name="serviceType">请求的服务类型。</param>
    /// <param name="value">集合实例。</param>
    /// <returns>是集合形态返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// <para>
    /// 只在**没有显式注册**该集合类型时接管，避免挡住用户的注册。
    /// </para>
    /// <para>
    /// 必须先于注册查找执行：<c>IEnumerable&lt;T&gt;</c> 不是普通服务，注册表里不会有它。
    /// </para>
    /// </remarks>
    private bool TryResolveCollection(Type serviceType, out object value)
    {
        var elementType = CollectionElementType(serviceType);
        if (elementType is null || _shared.Registry.IsRegistered(new ServiceKey(serviceType, null)))
        {
            value = null!;
            return false;
        }

        var elements = ResolveAll(elementType);
        var array = Array.CreateInstance(elementType, elements.Count);
        for (var i = 0; i < elements.Count; i++)
        {
            array.SetValue(elements[i], i);
        }

        value = array;
        return true;
    }

    private static Type? CollectionElementType(Type serviceType)
    {
        if (serviceType.IsArray)
        {
            return serviceType.GetElementType();
        }

        if (serviceType.IsGenericType
            && serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return serviceType.GetGenericArguments()[0];
        }

        return null;
    }

    private object GetOrCreate(BeanRegistration registration, Type requestedType)
    {
        var closedType = CloseType(registration, requestedType);
        var identity = new InstanceKey(registration, closedType);

        return registration.Lifetime switch
        {
            BeanLifetime.Prototype => Create(registration, closedType),
            BeanLifetime.Singleton => _shared.GetOrAddSingleton(
                identity, registration, () => Create(registration, closedType)),
            _ => _scope.GetOrAdd(identity, registration, () => Create(registration, closedType)),
        };
    }

    private static Type CloseType(BeanRegistration registration, Type requestedType)
    {
        if (!registration.IsOpenGeneric)
        {
            return registration.ImplementationType;
        }

        if (!requestedType.IsConstructedGenericType)
        {
            throw new InjectionException(
                $"开放泛型注册 {registration.ImplementationType.Name} 只能用闭合泛型解析，"
                + $"实际请求的是 {requestedType.Name}。");
        }

        return registration.ImplementationType.MakeGenericType(requestedType.GetGenericArguments());
    }

    private object Create(BeanRegistration registration, Type closedType)
    {
        object? instance;

        if (registration.IsOpenGeneric)
        {
            // 开放泛型在解析时才闭合，拿不到扫描期元数据，因此只能做构造器注入。
            instance = OpenGenericFactory.Create(closedType, this);
        }
        else
        {
            var context = new ContainerActivationContext(this, _scopeView, registration, closedType);
            instance = registration.Factory is not null
                ? registration.Factory(context)
                : _shared.Activator.Activate(registration, context);
        }

        return instance ?? throw new InvalidOperationException(
            $"{registration} 的创建结果为 null，容器不允许注册 null 实例。");
    }
}

/// <summary>
/// 原生后端的作用域包装。
/// </summary>
internal sealed class BeanContainerScope : IServiceScope
{
    private readonly BeanContainer _container;
    private bool _disposed;

    internal BeanContainerScope(BeanContainer container) => _container = container;

    /// <inheritdoc />
    public IContainer Services => _container;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _container.Dispose();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
