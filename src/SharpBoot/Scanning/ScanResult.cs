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
/// 扫描结果：按注册顺序排列的组件描述，以及扫描期产生的诊断。
/// </summary>
public sealed class ScanResult
{
    /// <summary>已按 <c>[Order]</c> 与元数据顺序排好的组件描述。</summary>
    public IReadOnlyList<ComponentDescriptor> Components { get; init; } = [];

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

    /// <summary>被识别为切面的组件。</summary>
    public IEnumerable<ComponentDescriptor> Aspects
        => Components.Where(static c => c.Aspect is not null);

    /// <summary>由 <c>[@Bean]</c> 方法产出的组件。</summary>
    public IEnumerable<ComponentDescriptor> BeanMethods
        => Components.Where(static c => c.Source == RegistrationSource.BeanMethod);

    /// <summary>返回便于日志使用的摘要。</summary>
    /// <returns>形如 <c>3 components, 1 aspects, 0 diagnostics</c> 的文本。</returns>
    public override string ToString()
        => $"{Components.Count} components, {Aspects.Count()} aspects, {Diagnostics.Count} diagnostics";
}
