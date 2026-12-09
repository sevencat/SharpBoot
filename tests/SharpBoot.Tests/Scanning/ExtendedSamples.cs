using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Scanning.Samples;

/// <summary>
/// 组合注解：自身不是组件，但把元注解 <see cref="ComponentAttribute"/> 带上，
/// 并通过 <see cref="AliasForAttribute"/> 把 <see cref="ServiceName"/> 映射到 Bean 名称。
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
[Component]
public sealed class MyServiceAttribute : Attribute
{
    /// <summary>映射到 <see cref="ComponentAttribute.Name"/> 的服务名。</summary>
    [AliasFor("Name", Annotation = typeof(ComponentAttribute))]
    public string? ServiceName { get; set; }
}

/// <summary>用组合注解声明，且未显式标注 <c>[Component]</c>。</summary>
[MyService(ServiceName = "aliasService")]
public sealed class AliasAnnotatedService : IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.UnixEpoch;
}

/// <summary>使用 JSR-330 / JSR-250 注入标记的组件。</summary>
[Component]
public sealed class JsrStyleSample
{
    /// <summary>JSR-330 字段注入。</summary>
    [Inject]
    public IClock? Injected { get; set; }

    /// <summary>JSR-250 按名称注入，未显式给名时取成员名。</summary>
    [Resource("orderRepo")]
    public IClock? Named { get; set; }

    /// <summary>JSR-330 名称限定。</summary>
    [Inject]
    [Named("orderRepo")]
    public IClock? NamedByAttribute { get; set; }

    /// <summary>组合使用：<see cref="ResourceAttribute"/> 显式名优先于成员名。</summary>
    [Resource(Name = "explicitName", Required = false)]
    public IClock? Optional { get; set; }
}

/// <summary>显式声明要绑定的配置类型。</summary>
[Configuration]
[EnableConfigurationProperties(typeof(StorageOptions))]
[ConfigurationPropertiesScan("SharpBoot.Tests.Scanning.Samples.Options")]
public sealed class OptionsConfiguration
{
}

/// <summary>一个可绑定的配置类型。</summary>
[ConfigurationProperties("storage")]
public sealed class StorageOptions
{
    /// <summary>根路径。</summary>
    public string? Root { get; set; }
}

/// <summary>在注册阶段直接登记组件的注册器。</summary>
public sealed class SampleRegistrar : IImportBeanDefinitionRegistrar
{
    /// <summary>记录调用次数，便于测试断言。</summary>
    public static int Invocations { get; private set; }

    /// <inheritdoc />
    public void RegisterBeanDefinitions(IRegistrationContext context, Type importingType)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(importingType);
        Invocations++;
    }
}

/// <summary>导入注册器的宿主。</summary>
[Component]
[Import(typeof(SampleRegistrar))]
public sealed class RegistrarHost
{
}
