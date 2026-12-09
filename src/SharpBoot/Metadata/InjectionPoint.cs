using System.Reflection;

namespace SharpBoot.Metadata;

/// <summary>
/// 注入点的种类。
/// </summary>
public enum InjectionKind
{
    /// <summary>构造函数参数。</summary>
    ConstructorParameter = 0,

    /// <summary>属性。</summary>
    Property = 1,

    /// <summary>字段。</summary>
    Field = 2,

    /// <summary>方法参数（<c>[Autowired]</c> 方法）。</summary>
    MethodParameter = 3,
}

/// <summary>
/// 一个注入点的完整描述。引擎据此在激活期取值，不需要再次反射扫描注解。
/// </summary>
/// <remarks>
/// 该类型在注册期一次性构建，运行期只读，因此可以安全地被多个线程共享。
/// </remarks>
public sealed class InjectionPoint
{
    /// <summary>注入点种类。</summary>
    public required InjectionKind Kind { get; init; }

    /// <summary>承载该注入点的成员：属性、字段、构造器或方法。</summary>
    public required MemberInfo Member { get; init; }

    /// <summary>当注入点为参数时，对应的参数元数据；否则为 <see langword="null"/>。</summary>
    public ParameterInfo? Parameter { get; init; }

    /// <summary>被注入的目标类型。</summary>
    public required Type TargetType { get; init; }

    /// <summary>便于诊断的成员名，例如 <c>SampleService.Logger</c>。</summary>
    public required string DisplayName { get; init; }

    /// <summary>为 <see langword="false"/> 时解析失败不报错，注入 <see langword="null"/> 或默认值。</summary>
    public bool Required { get; init; } = true;

    /// <summary>按名称限定的 Bean 名（来自 <c>[Qualifier]</c>），为空表示按类型解析。</summary>
    public string? Qualifier { get; init; }

    /// <summary>配置文本（来自 <c>[Value]</c>），为空表示不是配置注入。</summary>
    public string? ValueText { get; init; }

    /// <summary><c>[Value]</c> 的缺省值。</summary>
    public object? ValueDefault { get; init; }

    /// <summary><c>[Value]</c> 解析失败时是否静默返回 <see langword="null"/>。</summary>
    public bool IgnoreUnresolvablePlaceholders { get; init; }

    /// <summary><c>[Value]</c> 的环境变量策略。</summary>
    public Attributes.EnvironmentVariableMode EnvironmentVariableMode { get; init; }
        = Attributes.EnvironmentVariableMode.Fallback;

    /// <summary>目标类型是否要求延迟解析（<c>[Lazy]</c>）。</summary>
    public bool IsLazy { get; init; }

    /// <summary>该注入点是否为配置注入（即带 <c>[Value]</c>）。</summary>
    public bool IsConfigurationValue => ValueText is not null;

    /// <summary>返回便于日志使用的文本表示。</summary>
    /// <returns>形如 <c>Property SampleService.Logger -&gt; ILogger</c> 的文本。</returns>
    public override string ToString()
        => $"{Kind} {DisplayName} -> {TargetType.Name}{(ValueText is null ? string.Empty : $" (value: {ValueText})")}";
}
