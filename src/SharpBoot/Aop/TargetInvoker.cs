using System.Collections.Concurrent;
using System.Reflection;

namespace SharpBoot.Aop;

/// <summary>
/// 目标方法调用与返回值适配：把 <c>Task</c> / <c>Task&lt;T&gt;</c> / <c>ValueTask</c> /
/// <c>ValueTask&lt;T&gt;</c> 统一成 <c>Task&lt;object?&gt;</c>，再把结果还原成声明类型。
/// </summary>
/// <remarks>
/// <para>
/// 通知链内部只处理一种形态：<c>Task&lt;object?&gt;</c>。
/// 这样链本身不必关心被拦截方法是不是异步，而适配只发生在边界上。
/// </para>
/// <para>
/// 同步方法上的异步链用 <c>GetAwaiter().GetResult()</c> 阻塞等待，
/// 不切线程池：切线程会改变 <c>SynchronizationContext</c> 语义，
/// 在 UI 或 ASP.NET 旧管道里可能引入死锁。
/// </para>
/// </remarks>
internal static class TargetInvoker
{
    private static readonly ConcurrentDictionary<Type, MethodInfo> AwaitTaskOfTMethods = new();
    private static readonly ConcurrentDictionary<Type, MethodInfo> AwaitValueTaskOfTMethods = new();
    private static readonly ConcurrentDictionary<Type, MethodInfo> ToTaskOfTMethods = new();
    private static readonly ConcurrentDictionary<Type, MethodInfo> ToValueTaskOfTMethods = new();

    private static readonly MethodInfo AwaitTaskOfTDefinition =
        typeof(TargetInvoker).GetMethod(nameof(AwaitTaskOfTAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo AwaitValueTaskOfTDefinition =
        typeof(TargetInvoker).GetMethod(nameof(AwaitValueTaskOfTAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ToTaskOfTDefinition =
        typeof(TargetInvoker).GetMethod(nameof(ToTaskOfTAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ToValueTaskOfTDefinition =
        typeof(TargetInvoker).GetMethod(nameof(ToValueTaskOfTAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    /// 调用目标方法；若其返回 awaitable 则等待，最终统一返回 <c>Task&lt;object?&gt;</c>。
    /// </summary>
    /// <param name="method">实现方法。</param>
    /// <param name="target">目标实例。</param>
    /// <param name="arguments">参数。</param>
    /// <returns>方法返回值；<c>void</c> 与无结果的 <c>Task</c> 返回 <see langword="null"/>。</returns>
    internal static async Task<object?> InvokeAsync(MethodInfo method, object target, object?[] arguments)
    {
        var result = method.Invoke(target, arguments);

        // 先按声明类型判断，再决定是否需要等待：
        // 只靠运行时类型会把「返回 Task 的方法返回了一个 Task 实例」误当成数据。
        var returnType = method.ReturnType;

        if (returnType == typeof(void))
        {
            return null;
        }

        if (returnType == typeof(Task))
        {
            await ((Task)result!).ConfigureAwait(false);
            return null;
        }

        if (returnType == typeof(ValueTask))
        {
            await ((ValueTask)result!).ConfigureAwait(false);
            return null;
        }

        if (returnType.IsGenericType)
        {
            var definition = returnType.GetGenericTypeDefinition();
            var inner = returnType.GetGenericArguments()[0];

            if (definition == typeof(Task<>))
            {
                var helper = AwaitTaskOfTMethods.GetOrAdd(
                    inner,
                    static type => AwaitTaskOfTDefinition.MakeGenericMethod(type));
                return await ((Task<object?>)helper.Invoke(null, [result])!).ConfigureAwait(false);
            }

            if (definition == typeof(ValueTask<>))
            {
                var helper = AwaitValueTaskOfTMethods.GetOrAdd(
                    inner,
                    static type => AwaitValueTaskOfTDefinition.MakeGenericMethod(type));
                return await ((Task<object?>)helper.Invoke(null, [result])!).ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>
    /// 把链的结果还原成方法声明的返回类型。
    /// </summary>
    /// <param name="returnType">方法声明返回类型。</param>
    /// <param name="chain">通知链执行结果。</param>
    /// <returns>可被 <c>DispatchProxy</c> 直接返回的值。</returns>
    internal static object? Adapt(Type returnType, Task<object?> chain)
    {
        if (returnType == typeof(void))
        {
            chain.GetAwaiter().GetResult();
            return null;
        }

        if (returnType == typeof(Task))
        {
            return chain;
        }

        if (returnType == typeof(ValueTask))
        {
            return new ValueTask(chain);
        }

        if (returnType.IsGenericType)
        {
            var definition = returnType.GetGenericTypeDefinition();
            var inner = returnType.GetGenericArguments()[0];

            if (definition == typeof(Task<>))
            {
                var helper = ToTaskOfTMethods.GetOrAdd(
                    inner,
                    static type => ToTaskOfTDefinition.MakeGenericMethod(type));
                return helper.Invoke(null, [chain]);
            }

            if (definition == typeof(ValueTask<>))
            {
                var helper = ToValueTaskOfTMethods.GetOrAdd(
                    inner,
                    static type => ToValueTaskOfTDefinition.MakeGenericMethod(type));
                return helper.Invoke(null, [chain]);
            }
        }

        return chain.GetAwaiter().GetResult();
    }

    private static async Task<object?> AwaitTaskOfTAsync<T>(object task)
        => await ((Task<T>)task).ConfigureAwait(false);

    private static async Task<object?> AwaitValueTaskOfTAsync<T>(object valueTask)
        => await ((ValueTask<T>)valueTask).ConfigureAwait(false);

    private static async Task<T> ToTaskOfTAsync<T>(Task<object?> chain)
        => (T)(await chain.ConfigureAwait(false))!;

    private static async ValueTask<T> ToValueTaskOfTAsync<T>(Task<object?> chain)
        => (T)(await chain.ConfigureAwait(false))!;
}
