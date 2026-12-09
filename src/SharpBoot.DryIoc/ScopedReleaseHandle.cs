using SharpBoot.Abstractions;

namespace SharpBoot.DryIoc;

/// <summary>
/// Scoped 实例的销毁钩子：借 <c>IScope.TrackDisposable</c> 把「执行 [PreDestroy]」挂到作用域释放上。
/// </summary>
/// <remarks>
/// <para>
/// DryIoc 只会 dispose 实现了 <see cref="IDisposable"/> 的实例，而 <c>[PreDestroy]</c> /
/// <c>DestroyMethod</c> 是注解声明的回调，与 <see cref="IDisposable"/> 无关。
/// 因此这里挂一个轻量代理：作用域释放时由它把控制权交回引擎。
/// </para>
/// <para>
/// <b>根容器也是作用域</b>：从根解析的 Scoped 实例没有 <c>IScope</c> 可挂，
/// 此时句柄由后端保存，容器释放时统一调用（<c>scope</c> 传 <see langword="null"/>，
/// 对应 store 里的根作用域键）。
/// </para>
/// <para>
/// 代理<b>不持有</b>资源、也不负责 dispose 真实实例——那是容器自己的职责。
/// 它只保证注解回调被执行，避免与 <see cref="IDisposable.Dispose"/> 重复释放。
/// </para>
/// </remarks>
internal sealed class ScopedReleaseHandle : IDisposable
{
    private static int _sequence;

    private readonly object _instance;
    private readonly BeanRegistration _registration;
    private readonly IBeanReleaser? _releaser;
    private readonly DryIocInstanceStore _store;
    private readonly object? _scope;
    private bool _disposed;

    internal ScopedReleaseHandle(
        object instance,
        BeanRegistration registration,
        IBeanReleaser? releaser,
        DryIocInstanceStore store,
        object? scope)
    {
        _instance = instance;
        _registration = registration;
        _releaser = releaser;
        _store = store;
        _scope = scope;
    }

    /// <summary>
    /// 取得本次登记的释放顺序值。
    /// </summary>
    /// <returns>递减的负数。</returns>
    /// <remarks>
    /// DryIoc 的规则是「order 小者先释放」。这里给负数有两个目的：
    /// <list type="number">
    /// <item>保证注解回调先于容器对 <see cref="IDisposable.Dispose"/> 的处理（后者用默认 order 0），
    /// 否则 <c>Dispose</c> 会先释放资源，<c>[PreDestroy]</c> 再执行就晚了。</item>
    /// <item>后创建的实例 order 更小，因此先释放——与单例的「逆序销毁」保持一致。</item>
    /// </list>
    /// </remarks>
    internal static int NextOrder() => -Interlocked.Increment(ref _sequence);

    /// <inheritdoc />
    /// <remarks>
    /// 先执行注解回调（<c>[PreDestroy]</c> → <c>DestroyMethod</c>），
    /// 再让 store 移除该实例并 <see cref="IDisposable.Dispose"/>——顺序不能反。
    /// 重复释放只执行一次。
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            // 自定义激活器可能不实现 IBeanReleaser，此时只做资源释放。
            _releaser?.Release(_instance, _registration);
        }
        finally
        {
            _store.ReleaseScope(_scope);
        }
    }
}
