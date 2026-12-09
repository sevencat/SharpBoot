using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Engine;

/// <summary>
/// 条件求值上下文：把注册表、配置、profile 与类型查找能力交给 <see cref="ConditionalAttribute"/>。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Registry"/> 直接使用容器后端，因此条件看到的「已注册」集合
/// 与真实注册状态一致，不会出现判断与结果脱节。
/// </para>
/// <para>
/// 表达式求值依赖 <see cref="IExpressionEngine"/>；未配置引擎时
/// <see cref="EvaluateExpression"/> 恒为 <see langword="false"/> 并记一条诊断，
/// 而不是静默通过——条件写错导致组件被悄悄跳过，比启动报错难查得多。
/// </para>
/// </remarks>
internal sealed class ConditionContext : IConditionContext
{
    private readonly IReadOnlyList<Assembly> _assemblies;
    private readonly IExpressionEngine? _expressions;
    private readonly ISharpBootDiagnostics? _diagnostics;
    private readonly List<string> _reportedExpressions = [];

    internal ConditionContext(
        IBeanRegistry registry,
        IConfigurationView configuration,
        IReadOnlyList<string> activeProfiles,
        IReadOnlyList<Assembly> assemblies,
        IExpressionEngine? expressions,
        ISharpBootDiagnostics? diagnostics)
    {
        Registry = registry;
        Configuration = configuration;
        ActiveProfiles = activeProfiles;
        _assemblies = assemblies;
        _expressions = expressions;
        _diagnostics = diagnostics;
    }

    /// <inheritdoc />
    public IBeanRegistry Registry { get; }

    /// <inheritdoc />
    public IConfigurationView Configuration { get; }

    /// <inheritdoc />
    public IReadOnlyCollection<string> ActiveProfiles { get; }

    /// <inheritdoc />
    [RequiresUnreferencedCode("按名称解析类型无法被裁剪器跟踪；本框架不承诺裁剪兼容。")]
    public Type? FindType(string fullName)
    {
        ArgumentNullException.ThrowIfNull(fullName);

        // 先查已加载类型，再逐个程序集找；两个路径都试是必要的：
        // 后加载的程序集里的类型不会出现在 AppDomain 缓存中。
        var loaded = Type.GetType(fullName, throwOnError: false);
        if (loaded is not null)
        {
            return loaded;
        }

        foreach (var assembly in _assemblies)
        {
            var type = assembly.GetType(fullName, throwOnError: false);
            if (type is not null)
            {
                return type;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool EvaluateExpression(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        if (_expressions is null)
        {
            if (_reportedExpressions.Contains(expression))
            {
                return false;
            }

            _reportedExpressions.Add(expression);
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.ExpressionEngineMissing,
                Message = $"条件表达式 '{expression}' 无法求值：未配置 IExpressionEngine。"
                    + "该条件将视为不成立，相关组件不会被注册。",
            });
            return false;
        }

        try
        {
            var value = _expressions.Evaluate(
                expression,
                new SimpleExpressionContext(Container: null, Root: null));

            return value switch
            {
                null => false,
                bool flag => flag,
                string text => bool.TryParse(text, out var parsed) && parsed,
                _ => Convert.ToBoolean(value, System.Globalization.CultureInfo.InvariantCulture),
            };
        }
        catch (Exception ex)
        {
            _diagnostics?.Write(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.ExpressionEvaluationFailed,
                Message = $"条件表达式 '{expression}' 求值失败，视为不成立：{ex.Message}",
            });
            return false;
        }
    }

    /// <summary>供条件表达式使用的最小上下文，不含容器访问能力。</summary>
    private sealed class SimpleExpressionContext : IExpressionContext
    {
        internal SimpleExpressionContext(IContainer? Container, object? Root)
        {
            this.Container = Container;
            this.Root = Root;
        }

        public IContainer? Container { get; }

        public object? Root { get; }

        public IReadOnlyDictionary<string, object?> Variables { get; } = new Dictionary<string, object?>();
    }
}
