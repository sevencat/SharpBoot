using SharpBoot.Attributes;

namespace SharpBoot.Tests.AutoConfiguration.Samples;

/// <summary>自动配置能提供的服务。</summary>
public interface IAutoService
{
    /// <summary>实现来源。</summary>
    string Source { get; }
}

/// <summary>自动配置的默认实现。</summary>
public sealed class DefaultAutoService : IAutoService
{
    /// <inheritdoc />
    public string Source => "default";
}

/// <summary>用户自定义的覆盖实现。</summary>
[Component]
public sealed class UserAutoService : IAutoService
{
    /// <inheritdoc />
    public string Source => "user";
}

/// <summary>最先把「默认实现」注册进来的自动配置。</summary>
[AutoConfiguration(Name = "CoreAutoConfiguration")]
public sealed class CoreAutoConfiguration
{
    /// <summary>只在用户没有自定义时提供默认实现。</summary>
    /// <returns>默认实现。</returns>
    [Bean]
    [ConditionalOnMissingBean(Types = [typeof(IAutoService)])]
    public IAutoService DefaultAuto() => new DefaultAutoService();
}

/// <summary>声明必须在 <see cref="CoreAutoConfiguration"/> 之后。</summary>
[AutoConfiguration(Name = "LateAutoConfiguration")]
[AutoConfigureAfter(typeof(CoreAutoConfiguration))]
public sealed class LateAutoConfiguration
{
    /// <summary>测试用 Bean。</summary>
    /// <returns>标记实例。</returns>
    [Bean]
    public Marker LateMarker() => new("late");
}

/// <summary>声明必须在 <see cref="LateAutoConfiguration"/> 之前。</summary>
[AutoConfiguration(Name = "EarlyAutoConfiguration")]
[AutoConfigureBefore(typeof(LateAutoConfiguration))]
public sealed class EarlyAutoConfiguration
{
    /// <summary>测试用 Bean。</summary>
    /// <returns>标记实例。</returns>
    [Bean]
    public Marker EarlyMarker() => new("early");
}

/// <summary>带整体排序权重的自动配置。</summary>
[AutoConfiguration]
[AutoConfigureOrder(-100)]
public sealed class HighestPriorityAutoConfiguration
{
}

/// <summary>循环依赖声明的自动配置之一。</summary>
[AutoConfiguration(Name = "CycleA")]
[AutoConfigureAfter(typeof(CycleBAutoConfiguration))]
public sealed class CycleAAutoConfiguration
{
}

/// <summary>循环依赖声明的自动配置之二。</summary>
[AutoConfiguration(Name = "CycleB")]
[AutoConfigureAfter(typeof(CycleAAutoConfiguration))]
public sealed class CycleBAutoConfiguration
{
}

/// <summary>用于观测执行顺序的标记类型。</summary>
public sealed class Marker
{
    /// <summary>创建实例。</summary>
    /// <param name="name">标记名。</param>
    public Marker(string name)
    {
        Name = name;
    }

    /// <summary>标记名。</summary>
    public string Name { get; }
}

/// <summary>未标注 <c>[AutoConfiguration]</c>，清单里出现时应被忽略。</summary>
public sealed class NotAnAutoConfiguration
{
}
