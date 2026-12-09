using SharpBoot.Abstractions;
using SharpBoot.Metadata;

namespace SharpBoot.Scanning;

/// <summary>
/// 一条待执行的注册器调用。注册器需要 <see cref="IRegistrationContext"/>，
/// 而扫描阶段还没有真实上下文，因此由引擎在注册阶段执行。
/// </summary>
/// <param name="RegistrarType">实现了 <c>IImportBeanDefinitionRegistrar</c> 的类型。</param>
/// <param name="ImportingType">声明该导入的类型。</param>
public sealed record PendingRegistrar(Type RegistrarType, Type ImportingType);

/// <summary>
/// 扫描结果：按<b>两阶段</b>划分的组件描述，以及扫描期产生的诊断。
/// </summary>
/// <remarks>
/// <para>
/// 两阶段是自动配置能工作的前提：
/// </para>
/// <list type="number">
/// <item><see cref="Components"/> —— 用户侧注册（扫描到的组件、<c>@Configuration</c> 的 <c>@Bean</c>、
/// <c>[Import]</c> 引入的类型）。引擎先注册这一批。</item>
/// <item><see cref="AutoConfigurations"/> —— 从 <c>SharpBoot.imports</c> 读到的自动配置类型，
/// 已按 <c>before</c>/<c>after</c> 排序。引擎在用户侧全部注册完之后才处理这一批。</item>
/// </list>
/// <para>
/// 因此自动配置里的 <c>[ConditionalOnMissingBean]</c> 能看到用户定义，实现「默认实现 + 用户覆盖」。
/// 若两批混在一起按单一顺序求值，自动配置可能先于用户配置注册，`OnMissingBean` 就失效了。
/// </para>
/// </remarks>
public sealed class ScanResult
{
    /// <summary>第一阶段：用户侧组件，已按 <c>[Order]</c> 与元数据顺序排好。</summary>
    public IReadOnlyList<ComponentDescriptor> Components { get; init; } = [];

    /// <summary>
    /// 第二阶段：自动配置类型，按 <c>[AutoConfigureOrder]</c> 与 <c>before</c>/<c>after</c> 排好序。
    /// </summary>
    /// <remarks>这些类型的组件描述要等引擎在第二阶段展开后才产生。</remarks>
    public IReadOnlyList<Type> AutoConfigurations { get; init; } = [];

    /// <summary>扫描期诊断。</summary>
    public IReadOnlyList<SharpBootDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>
    /// 通过 <c>[@EnableConfigurationProperties]</c> 显式声明要绑定的配置类型。
    /// </summary>
    public IReadOnlyList<Type> ConfigurationPropertyTypes { get; init; } = [];

    /// <summary>
    /// 通过 <c>[@ConfigurationPropertiesScan]</c> 声明的命名空间前缀，由绑定流程另行扫描。
    /// </summary>
    public IReadOnlyList<string> ConfigurationPropertyNamespaces { get; init; } = [];

    /// <summary>待引擎执行的注册器调用。</summary>
    public IReadOnlyList<PendingRegistrar> Registrars { get; init; } = [];

    /// <summary>
    /// 完整装配报告。仅在 <c>ScanOptions.CollectReport = true</c> 时非空。
    /// </summary>
    public RegistrationReport? Report { get; init; }

    /// <summary>被识别为切面的组件。</summary>
    public IEnumerable<ComponentDescriptor> Aspects
        => Components.Where(static c => c.Aspect is not null);

    /// <summary>由 <c>[@Bean]</c> 方法产出的组件。</summary>
    public IEnumerable<ComponentDescriptor> BeanMethods
        => Components.Where(static c => c.Source == RegistrationSource.BeanMethod);

    /// <summary>返回便于日志使用的摘要。</summary>
    /// <returns>形如 <c>3 components, 1 auto-configurations, 0 diagnostics</c> 的文本。</returns>
    public override string ToString()
        => $"{Components.Count} components, {AutoConfigurations.Count} auto-configurations, "
            + $"{Diagnostics.Count} diagnostics";
}
