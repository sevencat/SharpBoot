namespace SharpBoot.Attributes;

/// <summary>
/// 配置值来源与环境变量的关系。
/// </summary>
public enum EnvironmentVariableMode
{
    /// <summary>只从配置源读取，忽略环境变量。</summary>
    Never = 0,

    /// <summary>配置源取不到时回退到环境变量。这是默认行为。</summary>
    Fallback = 1,

    /// <summary>优先取环境变量，取不到再回退到配置源。</summary>
    Override = 2,
}

/// <summary>
/// 注入配置值。文本可包含 <c>${key}</c> 占位符与 <c>#{expr}</c> 表达式。
/// </summary>
/// <remarks>
/// <para>
/// 解析顺序（docs/decisions.md §6.4）：先递归替换 <c>${}</c>，再对 <c>#{}</c> 求值，
/// 最后按目标类型转换。整串只含一个占位或一个表达式时按目标类型返回强类型值，
/// 与文本混排时按字符串拼接。
/// </para>
/// <para>
/// 与 <see cref="AutowiredAttribute"/> 的区别：<c>[Value]</c> 取的是配置值，
/// <c>[Autowired]</c> 取的是容器里的服务。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Value("${app.name:unknown}")] public string? Name { get; set; }
/// [Value("${server.ports}")] public List&lt;int&gt;? Ports { get; set; }
/// [Value("#{2 + 3}")] public int Sum { get; set; }
/// </code>
/// </example>
[AttributeUsage(
    AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field,
    AllowMultiple = false,
    Inherited = true)]
public sealed class ValueAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="text">配置文本，例如 <c>${app.name:unknown}</c> 或 <c>#{2 + 3}</c>。</param>
    public ValueAttribute(string text)
    {
        Text = text;
    }

    /// <summary>配置文本。</summary>
    public string Text { get; }

    /// <summary>
    /// 解析失败时使用的缺省值。为 <see langword="null"/> 时按 <see cref="IgnoreUnresolvablePlaceholders"/> 决定行为。
    /// </summary>
    public object? DefaultValue { get; set; }

    /// <summary>解析失败时是否静默返回 <see langword="null"/>，默认 <see langword="false"/>（即抛异常）。</summary>
    public bool IgnoreUnresolvablePlaceholders { get; set; }

    /// <summary>环境变量策略，默认 <see cref="EnvironmentVariableMode.Fallback"/>。</summary>
    public EnvironmentVariableMode EnvironmentVariableMode { get; set; } = EnvironmentVariableMode.Fallback;
}
