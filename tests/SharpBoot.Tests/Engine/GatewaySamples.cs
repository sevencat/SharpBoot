using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Collection;

/// <summary>多实现服务接口。</summary>
public interface IGateway
{
    /// <summary>标识。</summary>
    string Id { get; }
}

/// <summary>具名实现之一。</summary>
[Service("alipay")]
public sealed class AlipayGateway : IGateway
{
    /// <inheritdoc />
    public string Id => "alipay";
}

/// <summary>具名实现之二。</summary>
[Service("wechat")]
public sealed class WechatGateway : IGateway
{
    /// <inheritdoc />
    public string Id => "wechat";
}

/// <summary>注入了列表与映射的消费方。</summary>
[Component]
public sealed class GatewayConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="list">全部实现。</param>
    /// <param name="map">名称到实现。</param>
    public GatewayConsumer(
        IEnumerable<IGateway> list,
        IReadOnlyDictionary<string, IGateway> map)
    {
        List = [.. list];
        Map = map;
    }

    /// <summary>集合注入结果。</summary>
    public IReadOnlyList<IGateway> List { get; }

    /// <summary>字典注入结果。</summary>
    public IReadOnlyDictionary<string, IGateway> Map { get; }
}

/// <summary>用可变字典形态注入的消费方。</summary>
[Component]
public sealed class MutableMapConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="map">可变字典。</param>
    public MutableMapConsumer(IDictionary<string, IGateway> map) => Map = map;

    /// <summary>注入结果。</summary>
    public IDictionary<string, IGateway> Map { get; }
}

/// <summary>用具体字典类型注入的消费方。</summary>
[Component]
public sealed class ConcreteMapConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="map">具体字典。</param>
    public ConcreteMapConsumer(Dictionary<string, IGateway> map) => Map = map;

    /// <summary>注入结果。</summary>
    public Dictionary<string, IGateway> Map { get; }
}
