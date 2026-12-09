using System.Reflection;

namespace SharpBoot.Abstractions;

/// <summary>
/// 一次被拦截调用的抽象视图，不暴露任何具体代理库的类型。
/// </summary>
public interface IAspectInvocation
{
    /// <summary>被拦截的目标实例。</summary>
    object Target { get; }

    /// <summary>被调用的目标方法（实现类型上的方法，而非接口方法）。</summary>
    MethodInfo Method { get; }

    /// <summary>
    /// 调用参数。这是目标方法的实际参数数组，改写元素即可改变传给目标方法的实参。
    /// </summary>
    /// <remarks>
    /// 刻意用数组而不是只读列表：Spring 的 <c>JoinPoint.getArgs()</c> 同样返回可写数组，
    /// 参数改写（脱敏、补默认值）是常见需求。长度由方法签名决定，不应改变。
    /// </remarks>
    object?[] Arguments { get; }

    /// <summary>返回值。通知可在调用后改写，或在短路时直接设置。</summary>
    object? ReturnValue { get; set; }

    /// <summary>继续执行下一个通知或目标方法。</summary>
    /// <returns>目标方法的返回值；已被改写时返回改写后的值。</returns>
    Task<object?> ProceedAsync();
}

/// <summary>
/// 一条切面通知。多条通知按 <c>@Order</c> 由外到内组成链。
/// </summary>
public interface IAspectAdvice
{
    /// <summary>执行通知。</summary>
    /// <param name="invocation">调用视图；通知内调用 <see cref="IAspectInvocation.ProceedAsync"/> 继续。</param>
    /// <returns>异步完成标记。</returns>
    Task InvokeAsync(IAspectInvocation invocation);
}

/// <summary>
/// 代理工厂契约。默认实现在运行期用 BCL 的 <c>DispatchProxy</c> 生成接口代理。
/// </summary>
/// <remarks>
/// 只支持接口代理：目标类型没有可代理接口时应跳过并给出诊断，而不是抛异常。
/// </remarks>
public interface IProxyFactory
{
    /// <summary>当前运行时（或配置）是否支持生成代理。</summary>
    bool IsSupported { get; }

    /// <summary>创建代理。</summary>
    /// <param name="serviceType">对外暴露的服务接口类型。</param>
    /// <param name="target">已激活的真实实例。</param>
    /// <param name="advices">按外到内排序的通知链。</param>
    /// <returns>代理实例；无法代理时返回 <paramref name="target"/> 本身。</returns>
    object Create(Type serviceType, object target, IReadOnlyList<IAspectAdvice> advices);
}

/// <summary>
/// 不做任何代理的工厂，用于 NativeAOT 等无法生成动态代码的运行时，使 AOP 降级为 no-op。
/// </summary>
public sealed class NullProxyFactory : IProxyFactory
{
    /// <summary>单例实例。</summary>
    public static NullProxyFactory Instance { get; } = new();

    private NullProxyFactory()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public object Create(Type serviceType, object target, IReadOnlyList<IAspectAdvice> advices)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(advices);
        return target;
    }
}
