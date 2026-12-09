using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Aop.Pointcuts;
using SharpBoot.Metadata;

namespace SharpBoot.Aop;

/// <summary>
/// 把扫描期得到的切面元数据织入激活流程：为匹配的服务接口生成代理，并实现 <c>[IgnoreAop]</c>。
/// </summary>
/// <remarks>
/// <para>
/// 织入点有三个，全部委托给本类，保证「同一目标 + 同一服务接口」只产生一个代理：
/// </para>
/// <list type="bullet">
/// <item>注入（构造器参数、属性/字段、注入方法）——<c>DefaultBeanActivator.ResolveByType</c>；</item>
/// <item>集合注入——<c>DefaultBeanActivator.CreateSequence</c>；</item>
/// <item>应用层直接从容器解析——<see cref="AopContainerView"/>。</item>
/// </list>
/// <para>
/// 代理实例按「目标实例 + 服务接口」记忆化，因此单例 Bean 在两次解析中拿到同一个代理。
/// 同一实现暴露多个接口时每个接口各自一个代理（<c>DispatchProxy</c> 一次只能代理一个接口），
/// 但底层目标实例仍是同一个。
/// </para>
/// <para>
/// 通知顺序遵循 docs/decisions.md §7.2：Around → Before → 目标 → AfterReturning →
/// AfterThrowing → After。实现方式是给每条通知分配
/// <c>切面顺序 × 10 + 种类序号</c>，交由 <see cref="AdviceChainBuilder"/> 做稳定排序：
/// 「先执行、后收尾」的通知序号更小，处在链的外层。
/// </para>
/// </remarks>
internal sealed class AspectWeaver
{
    // 种类序号决定同一顺序值下的嵌套关系：序号小者在外层。
    private const int AroundRank = 0;
    private const int BeforeRank = 1;
    private const int AfterRank = 2;
    private const int AfterReturningRank = 3;
    private const int AfterThrowingRank = 4;

    private readonly IReadOnlyList<AspectDescriptor> _aspects;
    private readonly IProxyFactory _proxyFactory;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private readonly ConcurrentDictionary<string, PointcutMatcher?> _matchers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(Type Service, Type Impl), IReadOnlyList<IAspectAdvice>> _chains = new();
    private readonly ConditionalWeakTable<object, ConcurrentDictionary<Type, object>> _proxies = new();
    private readonly ConcurrentDictionary<Type, byte> _reported = new();
    private readonly ConcurrentDictionary<Type, object> _instances = new();
    private readonly AsyncLocal<bool> _resolvingAspect = new();

    private IContainer? _container;

    /// <summary>创建实例。</summary>
    /// <param name="aspects">扫描期收集到的切面描述。</param>
    /// <param name="proxyFactory">代理工厂。</param>
    /// <param name="diagnostics">诊断输出目标。</param>
    internal AspectWeaver(
        IReadOnlyList<AspectDescriptor> aspects,
        IProxyFactory proxyFactory,
        ISharpBootDiagnostics? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(aspects);
        ArgumentNullException.ThrowIfNull(proxyFactory);

        _aspects = aspects;
        _proxyFactory = proxyFactory;
        _diagnostics = diagnostics;

        // 不写场景与 AOT 是同一件事：没有运行时动态代码，AOP 必须显式降级并留痕。
        if (_aspects.Count > 0 && !_proxyFactory.IsSupported)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.AopDisabled,
                Message = $"检测到 {_aspects.Count} 个切面，但当前代理工厂不支持生成代理，AOP 已降级为 no-op。",
            });
        }
    }

    /// <summary>织入是否可能生效（存在切面且代理工厂可用）。</summary>
    internal bool IsEnabled => _aspects.Count > 0 && _proxyFactory.IsSupported;

    /// <summary>设置容器。引擎在容器构建完成后调用，切面实例从该容器解析。</summary>
    /// <param name="container">容器。</param>
    internal void UseContainer(IContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);
        _container = container;
    }

    /// <summary>
    /// 按服务接口为目标实例织入代理。
    /// </summary>
    /// <param name="serviceType">调用方声明的服务类型。</param>
    /// <param name="target">已初始化的真实实例。</param>
    /// <param name="beanName">Bean 名称，供 <c>bean()</c> 切入点匹配；未知时为 <see langword="null"/>。</param>
    /// <returns>代理实例；无需或无法代理时返回 <paramref name="target"/>。</returns>
    internal object Weave(Type serviceType, object target, string? beanName = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(target);

        if (!IsEnabled || _container is null || _resolvingAspect.Value)
        {
            return target;
        }

        // 已代理的对象不再套一层，避免「注入一次 + 容器解析一次」的双重代理。
        if (target is AspectDispatchProxy)
        {
            return target;
        }

        if (!serviceType.IsInterface)
        {
            // 关键：不给「按实现类型」解析的调用织入，与 §7.1「不做类代理」一致。
            // 只有类型完全没有公开接口时才算「无法代理」，否则「按实现类解析」是正常用法，
            // 报告它会为每个单例产生一条误导性诊断。
            if (implHasNoInterface(target.GetType()))
            {
                ReportNoInterface(serviceType, target.GetType());
            }

            return target;
        }

        var chain = _chains.GetOrAdd(
            (serviceType, target.GetType()),
            key => BuildChain(key.Service, key.Impl, beanName));

        if (chain.Count == 0)
        {
            return target;
        }

        var proxies = _proxies.GetOrCreateValue(target);
        return proxies.GetOrAdd(serviceType, _ => _proxyFactory.Create(serviceType, target, chain));
    }

    /// <summary>批量织入，供集合解析使用。</summary>
    /// <param name="serviceType">元素服务类型。</param>
    /// <param name="targets">元素实例。</param>
    /// <returns>与输入等长的数组，元素为代理或原实例。</returns>
    internal object[] WeaveAll(Type serviceType, IReadOnlyList<object> targets)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(targets);

        if (!IsEnabled || targets.Count == 0)
        {
            return [.. targets];
        }

        var result = new object[targets.Count];
        for (var i = 0; i < targets.Count; i++)
        {
            result[i] = Weave(serviceType, targets[i]);
        }

        return result;
    }

    /// <summary>
    /// 为「服务接口 × 实现类型」构建通知链。
    /// </summary>
    /// <remarks>
    /// 链在类型级构建一次并缓存：每条通知先决定「适用哪些方法」，再用
    /// <see cref="GatedAdvice"/> 在运行期跳过不匹配的方法。这样不必为每个方法各建一条链。
    /// </remarks>
    private IReadOnlyList<IAspectAdvice> BuildChain(Type serviceType, Type implType, string? beanName)
    {
        var typeIgnore = implType.GetCustomAttribute<IgnoreAopAttribute>(inherit: true);

        // 键包含方法，值收集该通知适用的方法集合。
        var slots = new Dictionary<(Type Aspect, string Kind, int Order), (MethodInfo Advice, HashSet<MethodInfo> Methods, string Name)>();

        foreach (var method in implType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.DeclaringType == typeof(object))
            {
                continue;
            }

            var methodIgnore = method.GetCustomAttribute<IgnoreAopAttribute>(inherit: true);
            if (IsFullyIgnored(typeIgnore) || IsFullyIgnored(methodIgnore))
            {
                continue;
            }

            var target = new PointcutTarget(method, method.DeclaringType ?? implType, implType, beanName);

            foreach (var aspect in _aspects)
            {
                if (IsExcluded(typeIgnore, aspect.AspectType) || IsExcluded(methodIgnore, aspect.AspectType))
                {
                    continue;
                }

                foreach (var pointcut in aspect.Pointcuts)
                {
                    var matcher = GetMatcher(pointcut.Pointcut.Expression);
                    if (matcher is null || !matcher.Matches(target))
                    {
                        continue;
                    }

                    // 顺序值小者在外层；未显式声明时继承切面上声明的顺序。
                    var order = (pointcut.Order != 0 ? pointcut.Order : aspect.Order) * 10;

                    Add(AroundRank, pointcut.Around);
                    Add(BeforeRank, pointcut.Before);
                    Add(AfterReturningRank, pointcut.AfterReturning);
                    Add(AfterThrowingRank, pointcut.AfterThrowing);
                    Add(AfterRank, pointcut.After);

                    void Add(int rank, MethodInfo? advice)
                    {
                        if (advice is null)
                        {
                            return;
                        }

                        var key = (aspect.AspectType, AdviceKind(rank), order + rank);
                        if (!slots.TryGetValue(key, out var slot))
                        {
                            slot = (advice, [], $"{aspect.AspectType.Name}.{advice.Name}");
                            slots.Add(key, slot);
                        }

                        slot.Methods.Add(method);
                    }
                }
            }
        }

        if (slots.Count == 0)
        {
            return [];
        }

        var ordered = new List<OrderedAdvice>(slots.Count);
        foreach (var ((aspectType, kind, order), slot) in slots)
        {
            var advice = CreateAdvice(kind, aspectType, slot.Advice);
            if (advice is null)
            {
                continue;
            }

            ordered.Add(new OrderedAdvice(new GatedAdvice(advice, slot.Methods), order, slot.Name));
        }

        _ = serviceType;
        return AdviceChainBuilder.Build(ordered);
    }
    private static string AdviceKind(int rank) => rank switch
    {
        AroundRank => "around",
        BeforeRank => "before",
        AfterRank => "after",
        AfterReturningRank => "afterReturning",
        AfterThrowingRank => "afterThrowing",
        _ => rank.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    private PointcutMatcher? GetMatcher(string expression)
        => _matchers.GetOrAdd(expression, static text =>
        {
            try
            {
                return PointcutMatcher.Create(text);
            }
            catch (PointcutException)
            {
                // 表达式错误由扫描期诊断负责报告；这里静默跳过，避免运行期反复抛。
                return null;
            }
        });

    /// <summary>把通知方法包装成通知原语；签名非法时返回 <see langword="null"/> 并记诊断。</summary>
    private IAspectAdvice? CreateAdvice(string kind, Type aspectType, MethodInfo method)
    {
        var aspect = ResolveAspect(aspectType);
        if (aspect is null)
        {
            return null;
        }

        try
        {
            return kind switch
            {
                "before" => AspectAdvices.Before(
                    invocation => InvokeAsync(aspect, method, invocation, exception: null, proceed: null)),
                "around" => AspectAdvices.Around(
                    (invocation, proceed) => InvokeAsync(aspect, method, invocation, exception: null, proceed)),
                "after" => AspectAdvices.After(
                    invocation => InvokeAsync(aspect, method, invocation, exception: null, proceed: null)),
                "afterReturning" => AspectAdvices.AfterReturning(
                    invocation => InvokeAsync(aspect, method, invocation, exception: null, proceed: null)),
                "afterThrowing" => AspectAdvices.AfterThrowing(
                    (invocation, ex) => InvokeAsync(aspect, method, invocation, ex, proceed: null),
                    method.GetCustomAttribute<AfterThrowingAttribute>(inherit: true)?.ExceptionType),
                _ => null,
            };
        }
        catch (InjectionException ex)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.LifecycleMethodInvalid,
                Message = $"{aspectType.Name}.{method.Name} 不能作为 {kind} 通知：{ex.Message}",
                Source = aspectType,
            });
            return null;
        }
    }

    private object? ResolveAspect(Type aspectType)
    {
        if (_container is null)
        {
            return null;
        }

        return _instances.GetOrAdd(aspectType, type =>
        {
            // 解析切面自身期间关闭织入：切面若被自己的切入点匹配，会无限递归。
            _resolvingAspect.Value = true;
            try
            {
                return _container.Resolve(ServiceKey.Of(type));
            }
            finally
            {
                _resolvingAspect.Value = false;
            }
        });
    }

    /// <summary>按约定绑定通知方法参数并执行，返回其可能的结果值。</summary>
    private static async Task<object?> InvokeAsync(
        object aspect,
        MethodInfo method,
        IAspectInvocation invocation,
        Exception? exception,
        Func<Task<object?>>? proceed)
    {
        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            var type = parameters[i].ParameterType;
            arguments[i] = BindArgument(type, invocation, exception, proceed)
                ?? throw new InjectionException(
                    $"参数 {parameters[i].Name} 的类型 {type.Name} 不受支持。"
                    + "通知方法只接受 IAspectInvocation、Exception 与 Func<Task<object?>>。");
        }

        var result = await TargetInvoker.InvokeAsync(method, aspect, arguments).ConfigureAwait(false);

        // 环绕通知：方法体可能没有调用 ProceedAsync，此时沿用链上已有的返回值。
        if (proceed is not null && result is null && invocation.ReturnValue is not null)
        {
            return invocation.ReturnValue;
        }

        return result;
    }

    private static object? BindArgument(
        Type type,
        IAspectInvocation invocation,
        Exception? exception,
        Func<Task<object?>>? proceed)
    {
        if (type == typeof(IAspectInvocation))
        {
            return invocation;
        }

        if (type == typeof(Exception) || (exception is not null && type.IsInstanceOfType(exception)))
        {
            return exception;
        }

        if (type == typeof(Func<Task<object?>>))
        {
            return proceed;
        }

        return null;
    }

    private static bool IsFullyIgnored(IgnoreAopAttribute? ignore)
        => ignore is not null && (ignore.Targets is null || ignore.Targets.Length == 0);

    /// <summary>判断类型是否完全没有公开接口（此时切面无处可用）。</summary>
    private static bool implHasNoInterface(Type implType)
        => !implType.GetInterfaces().Any(static contract => contract.IsPublic);

    private static bool IsExcluded(IgnoreAopAttribute? ignore, Type aspectType)
        => ignore?.Targets is { Length: > 0 } targets && Array.IndexOf(targets, aspectType) >= 0;

    private void ReportNoInterface(Type serviceType, Type implType)
    {
        if (!_reported.TryAdd(implType, 0) || _diagnostics is null)
        {
            return;
        }

        _diagnostics.Write(new SharpBootDiagnostic
        {
            Level = SharpBootDiagnosticLevel.Information,
            Code = DiagnosticCodes.AspectSkippedNoInterface,
            Message = $"{implType.Name} 的切面未生效：{serviceType.Name} 不是接口，本框架不做类代理。"
                + "请把切面作用在接口上，或改为通过接口解析。",
            Source = implType,
        });
    }

    /// <summary>按方法过滤的通知包装：不匹配的调用直接透传。</summary>
    private sealed class GatedAdvice : IAspectAdvice
    {
        private readonly IAspectAdvice _inner;
        private readonly HashSet<MethodInfo> _methods;

        internal GatedAdvice(IAspectAdvice inner, HashSet<MethodInfo> methods)
        {
            _inner = inner;
            _methods = methods;
        }

        public Task InvokeAsync(IAspectInvocation invocation)
        {
            ArgumentNullException.ThrowIfNull(invocation);
            return _methods.Contains(invocation.Method)
                ? _inner.InvokeAsync(invocation)
                : invocation.ProceedAsync();
        }
    }
}
