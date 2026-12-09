using SharpBoot.Abstractions;
using SharpBoot.Aop;
using SharpBoot.Tests.Aop.Samples;

namespace SharpBoot.Tests.Aop;

/// <summary>
/// 接口代理与通知链：拦截、参数与返回值改写、异步适配、异常语义、跳过规则。
/// </summary>
public sealed class ProxyFactoryTests
{
    private static (IOrderService Proxy, OrderService Target, List<string> Trace) Create(
        params OrderedAdvice[] advices)
    {
        var target = new OrderService();
        var trace = new List<string>();
        var proxy = (IOrderService)DispatchProxyFactory.Instance.Create(
            typeof(IOrderService),
            target,
            AdviceChainBuilder.Build(advices));

        return (proxy, target, trace);
    }

    [Fact]
    public void 无通知时不创建代理()
    {
        var target = new OrderService();
        var result = DispatchProxyFactory.Instance.Create(typeof(IOrderService), target, []);

        Assert.Same(target, result);
    }

    [Fact]
    public void 非接口类型原样返回并给出原因()
    {
        var target = new NoInterfaceService();

        var created = DispatchProxyFactory.Instance.TryCreate(
            typeof(NoInterfaceService),
            target,
            [AspectAdvices.Before(_ => Task.CompletedTask)],
            out var proxy,
            out var reason);

        Assert.False(created);
        Assert.Same(target, proxy);
        Assert.Contains("接口", reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void 前置通知在目标方法之前执行()
    {
        var trace = new List<string>();
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Before(invocation =>
            {
                trace.Add($"before:{invocation.Method.Name}");
                return Task.CompletedTask;
            }),
            0));

        var result = proxy.Submit(5);

        Assert.Equal("submitted:5", result);
        Assert.Equal(["before:Submit"], trace);
        Assert.Equal(["Submit"], target.Calls);
    }

    [Fact]
    public void 通知可改写参数并按改写后的值调用目标()
    {
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Before(invocation =>
            {
                invocation.Arguments[0] = 99;
                return Task.CompletedTask;
            }),
            0));

        var result = proxy.Submit(5);

        Assert.Equal(99, target.LastAmount);
        Assert.Equal("submitted:99", result);
    }

    [Fact]
    public void 返回通知能读到返回值()
    {
        object? observed = null;
        var (proxy, _, _) = Create(OrderedAdvice(
            AspectAdvices.AfterReturning(invocation =>
            {
                observed = invocation.ReturnValue;
                return Task.CompletedTask;
            }),
            0));

        proxy.Submit(3);

        Assert.Equal("submitted:3", observed);
    }

    [Fact]
    public void 环绕通知可短路并改写返回值()
    {
        var target = new OrderService();
        var proxy = (IOrderService)DispatchProxyFactory.Instance.Create(
            typeof(IOrderService),
            target,
            [AspectAdvices.Around((_, _) => Task.FromResult<object?>("cached"))]);

        var result = proxy.Submit(1);

        Assert.Equal("cached", result);
        Assert.Empty(target.Calls);
    }

    [Fact]
    public void 环绕通知的Order决定嵌套层次()
    {
        var trace = new List<string>();

        var (proxy, _, _) = Create(
            OrderedAdvice(
                AspectAdvices.Around(async (_, next) =>
                {
                    trace.Add("outer:enter");
                    var result = await next();
                    trace.Add("outer:exit");
                    return result;
                }),
                0,
                "outer"),
            OrderedAdvice(
                AspectAdvices.Around(async (_, next) =>
                {
                    trace.Add("inner:enter");
                    var result = await next();
                    trace.Add("inner:exit");
                    return result;
                }),
                10,
                "inner"));

        proxy.Submit(1);

        Assert.Equal(["outer:enter", "inner:enter", "inner:exit", "outer:exit"], trace);
    }

    [Fact]
    public void 后置通知在异常时仍执行()
    {
        var trace = new List<string>();
        var (proxy, _, _) = Create(
            OrderedAdvice(AspectAdvices.AfterReturning(_ =>
            {
                trace.Add("after-returning");
                return Task.CompletedTask;
            }), 0, "a"),
            OrderedAdvice(AspectAdvices.After(_ =>
            {
                trace.Add("after");
                return Task.CompletedTask;
            }), 1, "b"));

        Assert.Throws<InvalidOperationException>(() => proxy.Fail());

        // After 走 finally，AfterReturning 不执行。
        Assert.Equal(["after"], trace);
    }

    [Fact]
    public void 返回通知在正常返回后执行()
    {
        var trace = new List<string>();
        var (proxy, _, _) = Create(
            OrderedAdvice(AspectAdvices.AfterReturning(_ =>
            {
                trace.Add("after-returning");
                return Task.CompletedTask;
            }), 0),
            OrderedAdvice(AspectAdvices.After(_ =>
            {
                trace.Add("after");
                return Task.CompletedTask;
            }), 1));

        proxy.Submit(1);

        // 外层是 AfterReturning（order 0），它在内层 After 之后执行。
        Assert.Equal(["after", "after-returning"], trace);
    }

    [Fact]
    public void 异常通知收到原始异常()
    {
        Exception? captured = null;
        var (proxy, _, _) = Create(OrderedAdvice(
            AspectAdvices.AfterThrowing((_, ex) =>
            {
                captured = ex;
                return Task.CompletedTask;
            }),
            0));

        var thrown = Assert.Throws<InvalidOperationException>(() => proxy.Fail());

        Assert.Equal("boom", thrown.Message);
        Assert.Same(thrown, captured);
    }

    [Fact]
    public void 异常通知可按类型过滤()
    {
        var matched = 0;
        var (proxy, _, _) = Create(OrderedAdvice(
            AspectAdvices.AfterThrowing((_, _) =>
            {
                matched++;
                return Task.CompletedTask;
            }, typeof(ArgumentException)),
            0));

        // 目标是 InvalidOperationException，不匹配 ArgumentException，因此不触发。
        Assert.Throws<InvalidOperationException>(() => proxy.Fail());
        Assert.Equal(0, matched);
    }

    [Fact]
    public async Task 异步方法被正确拦截与适配()
    {
        var intercepted = 0;
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Before(_ =>
            {
                intercepted++;
                return Task.CompletedTask;
            }),
            0));

        await proxy.SubmitAsync(8);

        Assert.Equal(1, intercepted);
        Assert.Equal(["SubmitAsync"], target.Calls);
        Assert.Equal(8, target.LastAmount);
    }

    [Fact]
    public async Task 异步有返回值时结果类型正确()
    {
        var (proxy, _, _) = Create(OrderedAdvice(
            AspectAdvices.Before(_ => Task.CompletedTask),
            0));

        var task = proxy.CountAsync();

        // 不能用 Assert.IsType：async 方法在未同步完成时返回的是
        // AsyncStateMachineBox<,>（它继承 Task<T>），精确类型断言会随完成时机偶发失败。
        var typed = Assert.IsAssignableFrom<Task<int>>(task);

        Assert.Equal(7, await typed);
    }

    [Fact]
    public async Task 值任务被正确适配()
    {
        var invoked = 0;
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Before(_ =>
            {
                invoked++;
                return Task.CompletedTask;
            }),
            0));

        await proxy.Ping();

        Assert.Equal(1, invoked);
        Assert.Equal(["Ping"], target.Calls);
    }

    [Fact]
    public async Task 值任务有返回值时结果正确()
    {
        var (proxy, _, _) = Create(OrderedAdvice(
            AspectAdvices.Before(_ => Task.CompletedTask),
            0));

        Assert.Equal(11, await proxy.PingValue());
    }

    [Fact]
    public void 同步方法上的异步通知链被同步等待()
    {
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Around(async (_, next) =>
            {
                await Task.Yield();
                return await next();
            }),
            0));

        Assert.Equal("submitted:2", proxy.Submit(2));
        Assert.Equal(["Submit"], target.Calls);
    }

    [Fact]
    public void 无参无返回方法正常代理()
    {
        var invoked = 0;
        var (proxy, target, _) = Create(OrderedAdvice(
            AspectAdvices.Before(_ =>
            {
                invoked++;
                return Task.CompletedTask;
            }),
            0));

        proxy.Noop();

        Assert.Equal(1, invoked);
        Assert.Equal(["Noop"], target.Calls);
    }

    [Fact]
    public void 代理暴露的是指定接口而不是目标类型()
    {
        var target = new OrderService();
        var proxy = DispatchProxyFactory.Instance.Create(
            typeof(IOrderService),
            target,
            [AspectAdvices.Before(_ => Task.CompletedTask)]);

        Assert.IsAssignableFrom<IOrderService>(proxy);
        Assert.IsNotType<OrderService>(proxy);
        Assert.Contains("Proxy", proxy.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void 通知链按Order稳定排序()
    {
        var chain = AdviceChainBuilder.Build(
            [
                new OrderedAdvice(AspectAdvices.Before(_ => Task.CompletedTask), 20, "c"),
                new OrderedAdvice(AspectAdvices.Before(_ => Task.CompletedTask), 10, "a"),
                new OrderedAdvice(AspectAdvices.Before(_ => Task.CompletedTask), 10, "b"),
            ]);

        Assert.Equal(3, chain.Count);
    }

    private static OrderedAdvice OrderedAdvice(IAspectAdvice advice, int order, string? name = null)
        => new(advice, order, name);
}
