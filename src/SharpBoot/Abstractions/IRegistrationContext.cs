namespace SharpBoot.Abstractions;

/// <summary>
/// 代码式注册上下文，供 <see cref="IocModule"/> 与 <c>ImportSelector</c> 使用。
/// </summary>
public interface IRegistrationContext : IBeanRegistry
{
    /// <summary>登记一条注册声明。</summary>
    /// <param name="registration">注册声明。</param>
    void Add(BeanRegistration registration);

    /// <summary>把一个已存在的实例登记为服务。</summary>
    /// <param name="instance">已创建且完成注入的实例。</param>
    /// <param name="services">该实例对外暴露的服务键。</param>
    /// <remarks>以本方式登记的实例由调用方负责生命周期，容器不会调用其销毁方法。</remarks>
    void AddInstance(object instance, params ServiceKey[] services);
}
