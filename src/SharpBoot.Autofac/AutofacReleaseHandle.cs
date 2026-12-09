using SharpBoot.Abstractions;

namespace SharpBoot.Autofac;

/// <summary>
/// Scoped 实例的释放钩子：先执行注解回调，再释放 <see cref="IDisposable"/>。
/// </summary>
/// <remarks>
/// <para>
/// 由后端挂到实例所属作用域的 <c>ILifetimeScope.Disposer</c> 上：根容器与
/// <c>CreateScope()</c> 出来的子作用域走的是同一条路径，不需要额外区分。
/// </para>
/// <para>
/// Autofac 的 <c>Disposer</c> 是栈结构，因此释放顺序天然是「后创建先释放」，
/// 与单例的销毁顺序一致。
/// </para>
/// <para>
/// 为什么不把注解回调和释放拆成 <c>OnRelease</c> + 容器自己的 <see cref="IDisposable.Dispose"/>：
/// 那样两者的先后顺序不由我们控制，而 <c>[PreDestroy]</c> 必须在 <see cref="IDisposable.Dispose"/>
/// 之前执行（回调里可能还要用资源）。收进同一个句柄后顺序固定，且与 DryIoc 的
/// <c>ScopedReleaseHandle</c> 完全对称。
/// </para>
/// </remarks>
internal sealed class AutofacReleaseHandle : IDisposable
{
    private readonly object _instance;
    private readonly BeanRegistration _registration;
    private readonly IBeanReleaser? _releaser;

    internal AutofacReleaseHandle(
        object instance,
        BeanRegistration registration,
        IBeanReleaser? releaser)
    {
        _instance = instance;
        _registration = registration;
        _releaser = releaser;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 自定义激活器可能不实现 <see cref="IBeanReleaser"/>，此时只做资源释放。
    /// </remarks>
    public void Dispose()
    {
        try
        {
            _releaser?.Release(_instance, _registration);
        }
        finally
        {
            (_instance as IDisposable)?.Dispose();
        }
    }
}
