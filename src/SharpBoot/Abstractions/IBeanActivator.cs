namespace SharpBoot.Abstractions;

/// <summary>
/// 实例创建器：把「创建实例」这件事从容器后端剥离出来。
/// </summary>
/// <remarks>
/// 后端只负责注册、生命周期、服务键与作用域；构造器选择、属性注入、配置注入、
/// 生命周期回调与代理替换全部由引擎通过本接口完成。这样换后端不需要重写激活逻辑。
/// </remarks>
public interface IBeanActivator
{
    /// <summary>创建并完成注入的实例。</summary>
    /// <param name="registration">注册声明。</param>
    /// <param name="context">激活上下文。</param>
    /// <returns>实例。</returns>
    object Activate(BeanRegistration registration, IActivationContext context);
}
