namespace SharpBoot.Abstractions;

/// <summary>
/// 代码式模块基类：把一组注册集中到一处，由引擎在注册阶段调用 <see cref="Configure"/>。
/// </summary>
/// <remarks>
/// 与 <c>Autofac.Module</c> 没有继承关系，也不假设任何容器实现；
/// 后端内嵌容器程序集后，<c>Autofac.Module</c> 甚至不会出现在可见类型中。
/// </remarks>
public abstract class IocModule : IIocModule
{
    /// <summary>在注册阶段被调用，用于向容器登记组件。</summary>
    /// <param name="context">注册上下文。</param>
    /// <remarks>默认实现为空，派生类按需覆写。</remarks>
    public virtual void Configure(IRegistrationContext context)
    {
    }
}
