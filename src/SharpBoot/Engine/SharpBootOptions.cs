namespace SharpBoot.Engine;

/// <summary>
/// 引擎启动选项。
/// </summary>
/// <remarks>
/// 由 <see cref="SharpBootBuilder"/> 填充；直接构造也可，但要注意
/// <see cref="BackendFactory"/> 必须能接收引擎提供的 <see cref="Abstractions.IBeanActivator"/>。
/// </remarks>
public sealed class SharpBootOptions
{
    /// <summary>扫描参数。</summary>
    public required Scanning.ScanOptions Scan { get; init; }

    /// <summary>配置视图。</summary>
    public required Abstractions.IConfigurationView Configuration { get; init; }

    /// <summary>配置值解析器；为 <see langword="null"/> 时由引擎按配置视图创建。</summary>
    public Abstractions.IPropertyResolver? PropertyResolver { get; init; }

    /// <summary>表达式引擎；为 <see langword="null"/> 时条件表达式一律视为不成立并记诊断。</summary>
    public Abstractions.IExpressionEngine? Expressions { get; init; }

    /// <summary>诊断输出目标。</summary>
    public Abstractions.ISharpBootDiagnostics? Diagnostics { get; init; }

    /// <summary>日志输出目标。</summary>
    public Abstractions.ISharpBootLogger Logger { get; init; } = Abstractions.NullSharpBootLogger.Instance;

    /// <summary>容器后端工厂，接收引擎构造的激活器。</summary>
    public required Func<Abstractions.IBeanActivator, Abstractions.IContainerBackend> BackendFactory { get; init; }

    /// <summary>要在注册前执行的模块。</summary>
    public IReadOnlyList<Abstractions.IIocModule> Modules { get; init; } = [];

    /// <summary>
    /// 代理工厂，默认 <see cref="Aop.DispatchProxyFactory.Instance"/>。
    /// </summary>
    /// <remarks>
    /// 传入 <see cref="Abstractions.NullProxyFactory"/> 可显式关闭 AOP（AOT 或排障时使用），
    /// 此时切面不生效并记 <see cref="Abstractions.DiagnosticCodes.AopDisabled"/> 诊断。
    /// </remarks>
    public Abstractions.IProxyFactory ProxyFactory { get; init; } = Aop.DispatchProxyFactory.Instance;

    /// <summary>是否在注册完成后立即用后端登记实例（默认 <see langword="true"/>）。</summary>
    public bool RegisterInstances { get; init; } = true;
}
