using System.Reflection;
using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 基于 BCL <c>DispatchProxy</c> 的接口代理基类。
/// </summary>
/// <remarks>
/// <para>
/// 按 spike 实测（docs/aop-proxy.md），本类必须 <b>public 且非 sealed</b>：
/// <c>DispatchProxy.Create</c> 会生成一个继承自它的类型，密封类直接失败。
/// 同理必须保留公开无参构造。
/// </para>
/// <para>
/// 一次只代理一个接口：同一实现类型暴露多个服务时，由 <see cref="DispatchProxyFactory"/>
/// 按接口分别创建代理，因此不同服务拿到的是不同代理实例。
/// </para>
/// </remarks>
public class AspectDispatchProxy : DispatchProxy
{
    private object _target = null!;
    private IReadOnlyList<IAspectAdvice> _advices = [];
    private InterfaceMethodMap _map = null!;

    /// <summary>配置代理。由工厂在创建后立即调用。</summary>
    /// <param name="target">真实实例。</param>
    /// <param name="serviceType">被代理的接口。</param>
    /// <param name="advices">按外到内排序的通知链。</param>
    internal void Configure(object target, Type serviceType, IReadOnlyList<IAspectAdvice> advices)
    {
        _target = target;
        _advices = advices;
        _map = InterfaceMethodMap.For(serviceType, target.GetType());
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        // DispatchProxy 传入的是接口方法；切面要按实现方法匹配。
        var implementation = _map.GetImplementation(targetMethod);
        var arguments = args ?? [];

        var invocation = AspectInvocation.Create(
            _target,
            implementation,
            arguments,
            _advices,
            TargetInvoker.InvokeAsync);

        return TargetInvoker.Adapt(targetMethod.ReturnType, invocation.ProceedAsync());
    }

    /// <summary>返回便于日志使用的文本。</summary>
    /// <returns>形如 <c>Proxy -&gt; Foo</c> 的文本。</returns>
    public override string ToString()
        => _target is null ? "Proxy" : $"Proxy -> {_target.GetType().Name}";
}
