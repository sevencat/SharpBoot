using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;

namespace SharpBoot.Tests.Engine.Samples;

/// <summary>自动配置提供的默认实现。</summary>
public interface IStorage
{
    /// <summary>实现来源。</summary>
    string Source { get; }
}

/// <summary>默认实现。</summary>
public sealed class DefaultStorage : IStorage
{
    /// <inheritdoc />
    public string Source => "default";
}

/// <summary>用户覆盖实现。</summary>
[Component]
public sealed class UserStorage : IStorage
{
    /// <inheritdoc />
    public string Source => "user";
}

/// <summary>只在用户未定义时注册默认实现——验证两阶段顺序。</summary>
[AutoConfiguration(Name = "StorageAutoConfiguration")]
public sealed class StorageAutoConfiguration
{
    /// <summary>默认实现。</summary>
    /// <returns>实例。</returns>
    [Bean]
    [ConditionalOnMissingBean(Types = [typeof(IStorage)])]
    public IStorage DefaultStorage() => new DefaultStorage();
}

/// <summary>只有在 IStorage 存在时才注册的自动配置。</summary>
[AutoConfiguration(Name = "StorageConsumerAutoConfiguration")]
[AutoConfigureAfter(typeof(StorageAutoConfiguration))]
public sealed class StorageConsumerAutoConfiguration
{
    /// <summary>依赖 IStorage 的组件。</summary>
    /// <returns>实例。</returns>
    [Bean]
    [ConditionalOnBean(Types = [typeof(IStorage)])]
    public StorageWatcher Watcher() => new();
}

/// <summary>自动配置产出的组件。</summary>
public sealed class StorageWatcher
{
}

/// <summary>条件始终不成立的自动配置。</summary>
[AutoConfiguration(Name = "NeverAutoConfiguration")]
[ConditionalOnProperty("never.enabled", HavingValue = "true")]
public sealed class NeverAutoConfiguration
{
    /// <summary>永不注册的 Bean。</summary>
    /// <returns>实例。</returns>
    [Bean]
    public NeverMarker NeverProduced() => new();
}

/// <summary>只由永不成立的自动配置产出，因此永远解析不到。</summary>
public sealed class NeverMarker
{
}

/// <summary>模块登记的组件。</summary>
public sealed class ModuleProvidedService
{
    /// <summary>实例标识。</summary>
    public string Source => "module";
}

/// <summary>测试模块。</summary>
public sealed class TestIocModule : IocModule
{
    /// <summary>记录调用次数。</summary>
    public static int ConfigureCount { get; private set; }

    /// <inheritdoc />
    public override void Configure(IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ConfigureCount++;

        context.Add(new BeanRegistration
        {
            ImplementationType = typeof(ModuleProvidedService),
            Services = [ServiceKey.Of<ModuleProvidedService>()],
        });
    }
}

/// <summary>注册器登记的组件。</summary>
public sealed class RegistrarProvidedService
{
}

/// <summary>测试注册器。</summary>
public sealed class TestRegistrar : IImportBeanDefinitionRegistrar
{
    /// <inheritdoc />
    public void RegisterBeanDefinitions(IRegistrationContext context, Type importingType)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Add(new BeanRegistration
        {
            ImplementationType = typeof(RegistrarProvidedService),
            Services = [ServiceKey.Of<RegistrarProvidedService>()],
        });
    }
}

/// <summary>导入注册器的宿主。</summary>
[Component]
[Import(typeof(TestRegistrar))]
public sealed class RegistrarHost
{
}

/// <summary>条件始终不成立的普通组件：扫描期可见，注册期被跳过。</summary>
[Component]
[ConditionalOnProperty("report.never", HavingValue = "true")]
public sealed class ConditionallySkippedComponent
{
}
