using System.Reflection;
using System.Runtime.CompilerServices;
using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 基于 BCL <c>DispatchProxy</c> 的 <see cref="IProxyFactory"/> 实现。
/// </summary>
/// <remarks>
/// <para>
/// 能力边界来自 spike 实测（docs/aop-proxy.md），这里逐条落实：
/// </para>
/// <list type="bullet">
/// <item><b>只支持接口代理</b>：非接口直接返回原对象，不抛异常——调用方据此记一条诊断即可。</item>
/// <item><b>不依赖异常类型判断失败</b>：<c>DispatchProxy</c> 抛的是 <c>ArgumentException</c> 而非 <c>NotSupportedException</c>，因此全部前置校验。</item>
/// <item><b>一次一个接口</b>：多接口实现由调用方按服务接口分别创建。</item>
/// <item><b>代理类型缓存</b>：同一接口只走一次 <c>Create</c> 的类型生成，之后直接复用生成的代理类型。</item>
/// </list>
/// </remarks>
public sealed class DispatchProxyFactory : IProxyFactory
{
    private readonly ISharpBootLogger _logger;

    /// <summary>创建实例。</summary>
    public DispatchProxyFactory()
        : this(NullSharpBootLogger.Instance)
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="logger">日志输出目标。</param>
    public DispatchProxyFactory(ISharpBootLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <summary>默认实例。</summary>
    public static DispatchProxyFactory Instance { get; } = new();

    /// <inheritdoc />
    public bool IsSupported => RuntimeFeature.IsDynamicCodeSupported;

    /// <inheritdoc />
    public object Create(Type serviceType, object target, IReadOnlyList<IAspectAdvice> advices)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(advices);

        if (TryCreate(serviceType, target, advices, out var proxy, out var reason))
        {
            return proxy;
        }

        if (reason is not null)
        {
            _logger.Log(SharpBootLogLevel.Debug, $"跳过代理 {serviceType.Name}：{reason}");
        }

        return target;
    }

    /// <summary>
    /// 尝试创建代理，失败时给出原因而不抛异常。
    /// </summary>
    /// <param name="serviceType">服务接口类型。</param>
    /// <param name="target">真实实例。</param>
    /// <param name="advices">通知链。</param>
    /// <param name="proxy">代理实例；失败时为 <paramref name="target"/>。</param>
    /// <param name="skipReason">跳过原因；成功或无需代理时为 <see langword="null"/>。</param>
    /// <returns>成功创建代理返回 <see langword="true"/>。</returns>
    public bool TryCreate(
        Type serviceType,
        object target,
        IReadOnlyList<IAspectAdvice> advices,
        out object proxy,
        out string? skipReason)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(advices);

        proxy = target;
        skipReason = null;

        if (advices.Count == 0)
        {
            return false;
        }

        if (!serviceType.IsInterface)
        {
            skipReason = "目标不是接口，本框架不做类代理";
            return false;
        }

        if (!serviceType.IsAssignableFrom(target.GetType()))
        {
            skipReason = $"{target.GetType().Name} 未实现 {serviceType.Name}";
            return false;
        }

        if (!IsSupported)
        {
            skipReason = "当前运行时不支持动态生成代理";
            return false;
        }

        try
        {
            // 不自己缓存代理类型：DispatchProxyGenerator 内部已按（基类, 接口）缓存生成的类型，
            // 反复 Create 只是实例化，不会再生成 IL。自己再缓存一层反而要处理
            // 生成类型的构造器可见性问题。
            var proxyInstance = DispatchProxy.Create(serviceType, typeof(AspectDispatchProxy));
            var aspectProxy = (AspectDispatchProxy)proxyInstance;
            aspectProxy.Configure(target, serviceType, advices);
            proxy = aspectProxy;
            return true;
        }
        catch (Exception ex)
        {
            // 这里的异常只可能来自类型生成（如接口含 byref-like 成员），
            // 视为「该接口不可代理」，让调用方继续用原对象。
            skipReason = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }
}
