namespace SharpBoot.Abstractions;

/// <summary>
/// 可选的销毁回调执行器：让容器后端在实例被释放时把控制权交回引擎。
/// </summary>
/// <remarks>
/// <para>
/// 单例的销毁由引擎在应用关闭时统一处理（逆序），不需要后端参与。
/// 但 <see cref="BeanLifetime.Scoped"/> 实例的存活期由作用域决定，只有后端知道
/// 「某个作用域正在释放」，因此后端在释放时调用本接口，由引擎执行
/// <c>[PreDestroy]</c> 与 <c>DestroyMethod</c>。
/// </para>
/// <para>
/// 设计成独立接口而不是给 <see cref="IBeanActivator"/> 加方法：
/// 这样自定义激活器的第三方实现不会被破坏——后端检测到激活器未实现本接口时，
/// 只是跳过回调执行（并在文档中说明该限制）。
/// </para>
/// </remarks>
public interface IBeanReleaser
{
    /// <summary>执行一个实例的销毁回调（<c>[PreDestroy]</c> → <c>DestroyMethod</c>）。</summary>
    /// <param name="instance">被释放的实例。</param>
    /// <param name="registration">对应的注册声明，提供组件元数据。</param>
    /// <remarks>
    /// 该方法可能被并发调用（多个作用域同时释放），实现需保证线程安全。
    /// 回调失败不应向容器抛出：容器的释放流程不能因为一个 Bean 出错而中断。
    /// </remarks>
    void Release(object instance, BeanRegistration registration);
}
