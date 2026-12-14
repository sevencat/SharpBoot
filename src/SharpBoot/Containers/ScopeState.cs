using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 一条注册在某次解析中的实例标识。
/// </summary>
/// <param name="Registration">注册声明，按引用比较。</param>
/// <param name="ClosedType">闭合后的实现类型；非泛型时等于实现类型本身。</param>
/// <remarks>
/// 用「注册 + 闭合类型」而不是服务键作缓存键：一条注册会向多个服务键暴露
/// （无名键、名称键、<c>[Primary]</c> 键），按服务键缓存会让同一 Bean 变成多份实例。
/// </remarks>
internal readonly record struct InstanceKey(BeanRegistration Registration, Type ClosedType);

/// <summary>
/// 一个作用域的实例缓存与释放队列。
/// </summary>
/// <remarks>
/// 根容器本身也是一个作用域，因此单例之外的缓存全部落在这里，根与子作用域走同一套逻辑。
/// 释放顺序是「后创建先释放」，与单例的销毁顺序一致。
/// </remarks>
internal sealed class ScopeState
{
    private readonly Dictionary<InstanceKey, object> _instances = [];
    private readonly List<(object Instance, BeanRegistration Registration)> _releaseOrder = [];
    private readonly object _sync = new();

    /// <summary>父作用域；根作用域为 <see langword="null"/>。</summary>
    internal ScopeState? Parent { get; init; }

    /// <summary>是否已释放。</summary>
    internal bool Disposed { get; private set; }

    /// <summary>取缓存实例，不存在时创建并登记释放。</summary>
    /// <param name="key">实例标识。</param>
    /// <param name="registration">注册声明。</param>
    /// <param name="closedType">闭合后的实现类型。</param>
    /// <param name="owner">发起解析的容器视图。</param>
    /// <param name="view">该视图对应的作用域包装。</param>
    /// <returns>实例。</returns>
    /// <exception cref="ObjectDisposedException">作用域已释放。</exception>
    /// <remarks>
    /// 不接收创建委托：闭包会在每次解析时分配（见 <see cref="InstanceFactory"/>）。
    /// 创建失败不写缓存，避免一次瞬时失败让该 Bean 永远拿不到实例。
    /// </remarks>
    internal object GetOrAdd(
        InstanceKey key,
        BeanRegistration registration,
        Type closedType,
        BeanContainer owner,
        IServiceScope? view)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);

            if (_instances.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var created = InstanceFactory.Create(owner.Shared, owner, view, registration, closedType);
            _instances[key] = created;
            _releaseOrder.Add((created, registration));
            return created;
        }
    }

    /// <summary>释放本作用域：逆序执行注解回调与 <see cref="IDisposable.Dispose"/>。</summary>
    /// <param name="releaser">注解回调执行器；为 <see langword="null"/> 时只做资源释放。</param>
    internal void Release(IBeanReleaser? releaser)
    {
        List<(object Instance, BeanRegistration Registration)> snapshot;
        lock (_sync)
        {
            if (Disposed)
            {
                return;
            }

            Disposed = true;
            snapshot = [.. _releaseOrder];
            _releaseOrder.Clear();
            _instances.Clear();
        }

        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            var (instance, registration) = snapshot[i];

            try
            {
                releaser?.Release(instance, registration);
            }
            catch (Exception)
            {
                // 单个回调失败不应中断其它实例的释放。
            }

            try
            {
                (instance as IDisposable)?.Dispose();
            }
            catch (Exception)
            {
                // 同上。
            }
        }
    }
}
