using System.Reflection;
using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 一次被拦截调用的实现，承载通知链的执行位置。
/// </summary>
/// <remarks>
/// <para>
/// 链上的每个节点拿到的是<strong>不同实例</strong>、但共享同一份
/// <see cref="InvocationState"/>。共享状态是必要的：
/// 内层改写的参数与外层读取的返回值必须是同一份，
/// 否则「Around 里改参数、After 里读返回值」这类写法会失效。
/// </para>
/// <para>
/// <see cref="ProceedAsync"/> 的语义是「执行下一个通知」；链到尾时调用目标方法。
/// 同一节点重复调用 <see cref="ProceedAsync"/> 会重复执行后续链，
/// 由通知自己负责只调一次（这与 Castle/Middleware 的约定一致）。
/// </para>
/// </remarks>
internal sealed class AspectInvocation : IAspectInvocation
{
    private readonly IReadOnlyList<IAspectAdvice> _advices;
    private readonly int _next;
    private readonly InvocationState _state;

    private AspectInvocation(
        object target,
        MethodInfo method,
        IReadOnlyList<IAspectAdvice> advices,
        int next,
        InvocationState state)
    {
        Target = target;
        Method = method;
        _advices = advices;
        _next = next;
        _state = state;
    }

    /// <summary>创建链首节点。</summary>
    /// <param name="target">目标实例。</param>
    /// <param name="method">实际被调用的实现方法。</param>
    /// <param name="arguments">参数数组；与目标方法共享同一份。</param>
    /// <param name="advices">按外到内排序的通知链。</param>
    /// <param name="invokeTarget">调用目标方法并等待其返回值。</param>
    /// <returns>链首调用视图。</returns>
    internal static AspectInvocation Create(
        object target,
        MethodInfo method,
        object?[] arguments,
        IReadOnlyList<IAspectAdvice> advices,
        Func<MethodInfo, object, object?[], Task<object?>> invokeTarget)
        => new(
            target,
            method,
            advices,
            0,
            new InvocationState(method, arguments, invokeTarget));

    /// <inheritdoc />
    public object Target { get; }

    /// <inheritdoc />
    /// <remarks>这是实现方法，不是接口方法；切面匹配与参数注入都基于它。</remarks>
    public MethodInfo Method { get; }

    /// <inheritdoc />
    public object?[] Arguments => _state.Arguments;

    /// <inheritdoc />
    public object? ReturnValue
    {
        get => _state.ReturnValue;
        set => _state.ReturnValue = value;
    }

    /// <summary>目标方法抛出的异常；未抛异常时为 <see langword="null"/>。</summary>
    public Exception? Exception => _state.Exception;

    /// <inheritdoc />
    public async Task<object?> ProceedAsync()
    {
        if (_next < _advices.Count)
        {
            await _advices[_next].InvokeAsync(Next()).ConfigureAwait(false);
            return _state.ReturnValue;
        }

        try
        {
            _state.ReturnValue = await _state
                .InvokeTarget(_state.Method, Target, _state.Arguments)
                .ConfigureAwait(false);
            return _state.ReturnValue;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // 反射调用会把目标异常包一层；剥掉，让 AfterThrowing 与调用方看到真实异常。
            _state.Exception = ex.InnerException;
            throw ex.InnerException;
        }
        catch (Exception ex)
        {
            _state.Exception = ex;
            throw;
        }
    }

    private AspectInvocation Next() => new(Target, Method, _advices, _next + 1, _state);

    /// <summary>链上所有节点共享的可变状态。</summary>
    private sealed class InvocationState
    {
        internal InvocationState(
            MethodInfo method,
            object?[] arguments,
            Func<MethodInfo, object, object?[], Task<object?>> invokeTarget)
        {
            Method = method;
            Arguments = arguments;
            InvokeTarget = invokeTarget;
        }

        internal MethodInfo Method { get; }

        internal object?[] Arguments { get; }

        internal Func<MethodInfo, object, object?[], Task<object?>> InvokeTarget { get; }

        internal object? ReturnValue { get; set; }

        internal Exception? Exception { get; set; }
    }
}
