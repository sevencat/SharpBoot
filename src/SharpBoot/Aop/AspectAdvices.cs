using SharpBoot.Abstractions;

namespace SharpBoot.Aop;

/// <summary>
/// 通知原语：把「前置/环绕/后置/返回/异常」五种语义封装成可组合的 <see cref="IAspectAdvice"/>。
/// </summary>
/// <remarks>
/// <para>
/// 语义细节由框架固定（docs/decisions.md §7.2），用户只提供回调：
/// </para>
/// <list type="bullet">
/// <item><b>Before</b>：先执行回调，再继续链。</item>
/// <item><b>Around</b>：回调拿到「继续」委托，自行决定调用与否、调用几次、是否改写返回值。</item>
/// <item><b>AfterReturning</b>：链正常结束后执行；抛异常时不执行。</item>
/// <item><b>AfterThrowing</b>：链抛异常时执行（可按异常类型过滤），之后继续抛出原异常。</item>
/// <item><b>After</b>：无论成功失败都执行，等价于 <c>finally</c>。</item>
/// </list>
/// <para>
/// 全部方法都完整转发返回值的路径：<c>ProceedAsync</c> 的返回值同时写入
/// <see cref="IAspectInvocation.ReturnValue"/>，因此「Around 短路返回」与
/// 「AfterReturning 读返回值」都能得到同一份数据。
/// </para>
/// </remarks>
public static class AspectAdvices
{
    /// <summary>创建前置通知。</summary>
    /// <param name="action">前置逻辑。</param>
    /// <returns>通知。</returns>
    public static IAspectAdvice Before(Func<IAspectInvocation, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new BeforeAdvice(action);
    }

    /// <summary>创建环绕通知。</summary>
    /// <param name="action">
    /// 环绕逻辑；第二个参数是「继续执行」委托，返回值即目标方法结果。
    /// </param>
    /// <returns>通知。</returns>
    public static IAspectAdvice Around(Func<IAspectInvocation, Func<Task<object?>>, Task<object?>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new AroundAdvice(action);
    }

    /// <summary>创建后置通知（finally 语义）。</summary>
    /// <param name="action">后置逻辑。</param>
    /// <returns>通知。</returns>
    public static IAspectAdvice After(Func<IAspectInvocation, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new AfterAdvice(action);
    }

    /// <summary>创建返回通知。</summary>
    /// <param name="action">返回后逻辑；此时 <see cref="IAspectInvocation.ReturnValue"/> 已就绪。</param>
    /// <returns>通知。</returns>
    public static IAspectAdvice AfterReturning(Func<IAspectInvocation, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new AfterReturningAdvice(action);
    }

    /// <summary>创建异常通知。</summary>
    /// <param name="action">异常处理逻辑。</param>
    /// <param name="exceptionType">只在该异常类型（含子类）下触发；为空表示任意异常。</param>
    /// <returns>通知。</returns>
    /// <remarks>处理后原异常仍会继续抛出，通知不能「吞掉」它。</remarks>
    public static IAspectAdvice AfterThrowing(Func<IAspectInvocation, Exception, Task> action, Type? exceptionType = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new AfterThrowingAdvice(action, exceptionType);
    }

    private sealed class BeforeAdvice : IAspectAdvice
    {
        private readonly Func<IAspectInvocation, Task> _action;

        internal BeforeAdvice(Func<IAspectInvocation, Task> action) => _action = action;

        public async Task InvokeAsync(IAspectInvocation invocation)
        {
            await _action(invocation).ConfigureAwait(false);
            await invocation.ProceedAsync().ConfigureAwait(false);
        }
    }

    private sealed class AroundAdvice : IAspectAdvice
    {
        private readonly Func<IAspectInvocation, Func<Task<object?>>, Task<object?>> _action;

        internal AroundAdvice(Func<IAspectInvocation, Func<Task<object?>>, Task<object?>> action)
            => _action = action;

        public async Task InvokeAsync(IAspectInvocation invocation)
        {
            var result = await _action(invocation, invocation.ProceedAsync).ConfigureAwait(false);

            // 环绕通知可能直接给值（短路）或改写返回值，统一写回状态供外层读取。
            invocation.ReturnValue = result;
        }
    }

    private sealed class AfterAdvice : IAspectAdvice
    {
        private readonly Func<IAspectInvocation, Task> _action;

        internal AfterAdvice(Func<IAspectInvocation, Task> action) => _action = action;

        public async Task InvokeAsync(IAspectInvocation invocation)
        {
            try
            {
                await invocation.ProceedAsync().ConfigureAwait(false);
            }
            finally
            {
                await _action(invocation).ConfigureAwait(false);
            }
        }
    }

    private sealed class AfterReturningAdvice : IAspectAdvice
    {
        private readonly Func<IAspectInvocation, Task> _action;

        internal AfterReturningAdvice(Func<IAspectInvocation, Task> action) => _action = action;

        public async Task InvokeAsync(IAspectInvocation invocation)
        {
            // 异常直接冒泡，不执行回调；这是与 After 的关键区别。
            await invocation.ProceedAsync().ConfigureAwait(false);
            await _action(invocation).ConfigureAwait(false);
        }
    }

    private sealed class AfterThrowingAdvice : IAspectAdvice
    {
        private readonly Func<IAspectInvocation, Exception, Task> _action;
        private readonly Type? _exceptionType;

        internal AfterThrowingAdvice(Func<IAspectInvocation, Exception, Task> action, Type? exceptionType)
        {
            _action = action;
            _exceptionType = exceptionType;
        }

        public async Task InvokeAsync(IAspectInvocation invocation)
        {
            try
            {
                await invocation.ProceedAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (_exceptionType is null || _exceptionType.IsInstanceOfType(ex))
            {
                await _action(invocation, ex).ConfigureAwait(false);
                throw;
            }
        }
    }
}
