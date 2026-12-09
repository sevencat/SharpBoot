using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;

namespace SharpBoot.Engine;

/// <summary>
/// 生命周期执行器：按固定顺序调用后置处理器、初始化与销毁回调。
/// </summary>
/// <remarks>
/// <para>
/// 顺序（docs/decisions.md §5.4）：
/// </para>
/// <code>
/// 构造 → 注入 → PostProcessor.Before → [PostConstruct] → InitMethod → PostProcessor.After
/// 释放时：[PreDestroy] → DestroyMethod
/// </code>
/// <para>
/// 每一个回调都允许返回 <c>Task</c>/<c>ValueTask</c>，同步等待；
/// 因为容器激活路径本身是同步的，异步回调在这里收敛，避免调用方到处 <c>async</c>。
/// </para>
/// </remarks>
internal sealed class LifecycleInvoker
{
    private readonly IReadOnlyList<IBeanPostProcessor> _processors;
    private readonly ISharpBootLogger _logger;
    private readonly ISharpBootDiagnostics? _diagnostics;

    internal LifecycleInvoker(
        IReadOnlyList<IBeanPostProcessor> processors,
        ISharpBootLogger logger,
        ISharpBootDiagnostics? diagnostics)
    {
        _processors = processors;
        _logger = logger;
        _diagnostics = diagnostics;
    }

    /// <summary>没有后置处理器、也不需要生命周期回调的空实例。</summary>
    internal static LifecycleInvoker Empty { get; } = new([], NullSharpBootLogger.Instance, null);

    /// <summary>
    /// 执行注入之后、初始化之前与之后的全流程。
    /// </summary>
    /// <param name="instance">已完成注入的实例。</param>
    /// <param name="descriptor">组件描述，提供生命周期方法。</param>
    /// <param name="serviceKey">服务键。</param>
    /// <returns>处理后的实例（可能被后置处理器替换）。</returns>
    internal object Initialize(object instance, ComponentDescriptor descriptor, ServiceKey serviceKey)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(descriptor);

        var current = instance;

        // 后置处理器本身不能被自己处理。
        if (!IsProcessorType(descriptor.ImplementationType))
        {
            foreach (var processor in _processors)
            {
                var replaced = processor.BeforeInitialization(current, serviceKey);
                if (replaced is not null && !ReferenceEquals(replaced, current))
                {
                    _logger.Log(
                        SharpBootLogLevel.Trace,
                        $"{processor.GetType().Name} 在初始化前替换了 {descriptor.DisplayName}");
                    current = replaced;
                }
            }
        }

        if (descriptor.PostConstruct is { } postConstruct)
        {
            InvokeCallback(postConstruct, current, descriptor, "PostConstruct");
        }

        if (descriptor.InitMethod is { Length: > 0 } initMethod)
        {
            InvokeNamedMethod(initMethod, current, descriptor, "InitMethod");
        }

        if (!IsProcessorType(descriptor.ImplementationType))
        {
            foreach (var processor in _processors)
            {
                var replaced = processor.AfterInitialization(current, serviceKey);
                if (replaced is not null && !ReferenceEquals(replaced, current))
                {
                    _logger.Log(
                        SharpBootLogLevel.Trace,
                        $"{processor.GetType().Name} 在初始化后替换了 {descriptor.DisplayName}");
                    current = replaced;
                }
            }
        }

        return current;
    }

    /// <summary>
    /// 执行销毁流程：<c>[PreDestroy]</c> → <c>DestroyMethod</c>。
    /// </summary>
    /// <param name="instance">实例。</param>
    /// <param name="descriptor">组件描述。</param>
    internal void Destroy(object instance, ComponentDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(descriptor);

        if (descriptor.PreDestroy is { } preDestroy)
        {
            // 销毁期不应因为某个回调失败而中断其它资源释放，因此逐个捕获并记诊断。
            Guard(() => InvokeCallback(preDestroy, instance, descriptor, "PreDestroy"), descriptor);
        }

        if (descriptor.DestroyMethod is { Length: > 0 } destroyMethod)
        {
            Guard(() => InvokeNamedMethod(destroyMethod, instance, descriptor, "DestroyMethod"), descriptor);
        }
    }

    private void InvokeCallback(
        System.Reflection.MethodInfo method,
        object instance,
        ComponentDescriptor descriptor,
        string kind)
    {
        _logger.Log(SharpBootLogLevel.Trace, $"{descriptor.DisplayName} 执行 {kind}.{method.Name}");

        var result = method.Invoke(instance, null);
        AwaitIfNeeded(result, $"{descriptor.DisplayName}.{method.Name}");
    }

    private void InvokeNamedMethod(
        string name,
        object instance,
        ComponentDescriptor descriptor,
        string kind)
    {
        var method = descriptor.ImplementationType.GetMethod(
            name,
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance,
            null,
            Type.EmptyTypes,
            null);

        if (method is null)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.LifecycleMethodInvalid,
                Message = $"{descriptor.DisplayName} 声明了 {kind} '{name}'，"
                    + "但类型上没有对应的公开无参实例方法。",
                Source = descriptor.ImplementationType,
            });
            return;
        }

        _logger.Log(SharpBootLogLevel.Trace, $"{descriptor.DisplayName} 执行 {kind}.{name}");
        AwaitIfNeeded(method.Invoke(instance, null), $"{descriptor.DisplayName}.{name}");
    }

    private void AwaitIfNeeded(object? result, string display)
    {
        switch (result)
        {
            case Task task:
                task.GetAwaiter().GetResult();
                break;
            case ValueTask valueTask:
                valueTask.AsTask().GetAwaiter().GetResult();
                break;
            default:
                // 有返回值的 awaitable 需要反射取结果；生命周期方法通常返回 void/Task，
                // 这里只处理最常见的 Task<T>。
                if (result is not null && result.GetType().IsGenericType
                    && result.GetType().GetGenericTypeDefinition() == typeof(Task<>))
                {
                    ((Task)result).GetAwaiter().GetResult();
                }

                break;
        }

        _ = display;
    }

    private void Guard(Action action, ComponentDescriptor descriptor)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.LifecycleCallbackFailed,
                Message = $"{descriptor.DisplayName} 的销毁回调抛出异常：{ex.Message}",
                Source = descriptor.ImplementationType,
            });
        }
    }

    private bool IsProcessorType(Type type)
        => typeof(IBeanPostProcessor).IsAssignableFrom(type);
}
