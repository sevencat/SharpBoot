using SharpBoot.Attributes;

namespace SharpBoot.Tests.Host;

/// <summary>依赖旧注册的组件。</summary>
[Component]
[ConditionalOnBean(Types = [typeof(ILegacyClock)])]
public sealed class LegacyClockConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="clock">旧注册的服务。</param>
    public LegacyClockConsumer(ILegacyClock clock) => Clock = clock;

    /// <summary>注入结果。</summary>
    public ILegacyClock Clock { get; }
}

/// <summary>用于验证原型语义的依赖。</summary>
public sealed class ServiceDependency
{
}
