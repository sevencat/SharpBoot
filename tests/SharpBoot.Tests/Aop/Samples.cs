using SharpBoot.Abstractions;
using SharpBoot.Aop;

namespace SharpBoot.Tests.Aop.Samples;

/// <summary>被切面拦截的服务接口。</summary>
public interface IOrderService
{
    /// <summary>同步方法。</summary>
    string Submit(int amount);

    /// <summary>异步方法。</summary>
    Task SubmitAsync(int amount);

    /// <summary>异步有返回值。</summary>
    Task<int> CountAsync();

    /// <summary>值任务。</summary>
    ValueTask Ping();

    /// <summary>值任务有返回值。</summary>
    ValueTask<int> PingValue();

    /// <summary>会抛异常的方法。</summary>
    void Fail();

    /// <summary>无参无返回。</summary>
    void Noop();
}

/// <summary>服务实现，记录被真实调用的方法。</summary>
public sealed class OrderService : IOrderService
{
    /// <summary>调用记录。</summary>
    public List<string> Calls { get; } = [];

    /// <summary>最后一次收到的金额。</summary>
    public int LastAmount { get; private set; }

    /// <inheritdoc />
    public string Submit(int amount)
    {
        Calls.Add("Submit");
        LastAmount = amount;
        return $"submitted:{amount}";
    }

    /// <inheritdoc />
    public async Task SubmitAsync(int amount)
    {
        await Task.Yield();
        Calls.Add("SubmitAsync");
        LastAmount = amount;
    }

    /// <inheritdoc />
    public async Task<int> CountAsync()
    {
        await Task.Yield();
        Calls.Add("CountAsync");
        return 7;
    }

    /// <inheritdoc />
    public ValueTask Ping()
    {
        Calls.Add("Ping");
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<int> PingValue()
    {
        Calls.Add("PingValue");
        return new ValueTask<int>(11);
    }

    /// <inheritdoc />
    public void Fail()
    {
        Calls.Add("Fail");
        throw new InvalidOperationException("boom");
    }

    /// <inheritdoc />
    public void Noop() => Calls.Add("Noop");
}

/// <summary>无法代理的类型：没有接口。</summary>
public sealed class NoInterfaceService
{
    /// <summary>方法。</summary>
    public string Run() => "run";
}
