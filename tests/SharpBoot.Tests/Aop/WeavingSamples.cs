using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Aop.Weaving;

/// <summary>记录通知执行顺序的共享日志。每个用例开始前清空。</summary>
public static class WeavingLog
{
    private static readonly List<string> Entries = [];

    /// <summary>追加一条记录。</summary>
    /// <param name="entry">记录内容。</param>
    public static void Add(string entry)
    {
        lock (Entries)
        {
            Entries.Add(entry);
        }
    }

    /// <summary>取当前记录快照。</summary>
    /// <returns>记录列表。</returns>
    public static IReadOnlyList<string> Snapshot()
    {
        lock (Entries)
        {
            return [.. Entries];
        }
    }

    /// <summary>清空记录。</summary>
    public static void Reset()
    {
        lock (Entries)
        {
            Entries.Clear();
        }
    }
}

/// <summary>被 <see cref="RecordingAspect"/> 织入的服务。</summary>
public interface IOrderService
{
    /// <summary>下单。</summary>
    /// <param name="id">订单号。</param>
    /// <returns>结果。</returns>
    string Place(string id);

    /// <summary>总会失败的方法，用于验证异常路径。</summary>
    void Fail();
}

/// <summary><see cref="IOrderService"/> 的实现。</summary>
[Service("orderService")]
public sealed class OrderService : IOrderService
{
    /// <inheritdoc />
    public string Place(string id)
    {
        WeavingLog.Add("target");
        return "ok:" + id;
    }

    /// <inheritdoc />
    public void Fail()
    {
        WeavingLog.Add("target");
        throw new InvalidOperationException("boom");
    }
}

/// <summary>五种通知齐全的切面。</summary>
[Aspect(Order = 0)]
[Component]
public sealed class RecordingAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("execution(* OrderService.*(..))")]
    public void Watch()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void OnBefore() => WeavingLog.Add("before");

    /// <summary>环绕通知。</summary>
    /// <param name="invocation">调用视图。</param>
    /// <param name="proceed">继续执行。</param>
    /// <returns>目标返回值。</returns>
    [Around]
    public async Task<object?> OnAround(IAspectInvocation invocation, Func<Task<object?>> proceed)
    {
        WeavingLog.Add("around-in");
        var result = await proceed().ConfigureAwait(false);
        WeavingLog.Add("around-out");
        return result;
    }

    /// <summary>返回通知。</summary>
    /// <param name="invocation">调用视图。</param>
    [AfterReturning]
    public void OnReturning(IAspectInvocation invocation) => WeavingLog.Add("after-returning");

    /// <summary>异常通知。</summary>
    /// <param name="exception">目标抛出的异常。</param>
    [AfterThrowing]
    public void OnThrowing(Exception exception) => WeavingLog.Add("after-throwing");

    /// <summary>后置通知。</summary>
    [After]
    public void OnAfter() => WeavingLog.Add("after");
}

/// <summary>类级 <see cref="IgnoreAopAttribute"/> 的服务。</summary>
public interface IIgnoredService
{
    /// <summary>执行。</summary>
    void Run();
}

/// <summary>整体排除切面的实现。</summary>
[IgnoreAop]
[Service]
public sealed class IgnoredService : IIgnoredService
{
    /// <inheritdoc />
    public void Run() => WeavingLog.Add("target");
}

/// <summary>匹配 <see cref="IgnoredService"/> 的切面。</summary>
[Aspect]
[Component]
public sealed class IgnoredAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("within(IgnoredService)")]
    public void Watch()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void OnBefore() => WeavingLog.Add("before");
}

/// <summary>只有部分方法被排除的服务。</summary>
public interface IPartialService
{
    /// <summary>会被织入。</summary>
    void Tracked();

    /// <summary>排除织入。</summary>
    void Skipped();
}

/// <summary>方法级 <see cref="IgnoreAopAttribute"/> 的实现。</summary>
[Service]
public sealed class PartialService : IPartialService
{
    /// <inheritdoc />
    public void Tracked() => WeavingLog.Add("tracked");

    /// <inheritdoc />
    [IgnoreAop]
    public void Skipped() => WeavingLog.Add("skipped");
}

/// <summary>匹配 <see cref="PartialService"/> 的切面。</summary>
[Aspect]
[Component]
public sealed class PartialAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("within(PartialService)")]
    public void Watch()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void OnBefore() => WeavingLog.Add("before");
}

/// <summary>没有接口、因此无法代理的服务。</summary>
[Service]
public sealed class NoInterfaceService
{
    /// <summary>执行。</summary>
    public void Run() => WeavingLog.Add("target");
}

/// <summary>匹配 <see cref="NoInterfaceService"/> 的切面。</summary>
[Aspect]
[Component]
public sealed class NoInterfaceAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("within(NoInterfaceService)")]
    public void Watch()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void OnBefore() => WeavingLog.Add("before");
}

/// <summary>可被短路的服务。</summary>
public interface ICachedService
{
    /// <summary>查询。</summary>
    /// <returns>结果。</returns>
    string Get();
}

/// <summary>会被短路、目标不会执行的实现。</summary>
[Service]
public sealed class CachedService : ICachedService
{
    /// <inheritdoc />
    public string Get()
    {
        WeavingLog.Add("target");
        return "real";
    }
}

/// <summary>不调用 <c>proceed</c> 的环绕切面。</summary>
[Aspect]
[Component]
public sealed class CachedAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("within(CachedService)")]
    public void Watch()
    {
    }

    /// <summary>环绕通知：直接返回缓存值。</summary>
    /// <param name="invocation">调用视图。</param>
    /// <param name="proceed">继续执行（本切面刻意不调用）。</param>
    /// <returns>缓存值。</returns>
    [Around]
    public Task<object?> OnAround(IAspectInvocation invocation, Func<Task<object?>> proceed)
        => Task.FromResult<object?>("cached");
}

/// <summary>用集合注入接收被织入服务的消费者。</summary>
[Component]
public sealed class OrderBatch
{
    /// <summary>创建实例。</summary>
    /// <param name="orders">注入的全部实现。</param>
    public OrderBatch(IEnumerable<IOrderService> orders) => Orders = [.. orders];

    /// <summary>注入结果。</summary>
    public IReadOnlyList<IOrderService> Orders { get; }
}
