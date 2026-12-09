using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Samples;

/// <summary>在构造器上使用 <c>Lazy&lt;T&gt;</c> 的组件。</summary>
[Component]
public sealed class LazyConstructorConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="single">按类型延迟解析。</param>
    /// <param name="named">按名称延迟解析。</param>
    /// <param name="missing">指向未注册类型，只在首次访问时报错。</param>
    public LazyConstructorConsumer(
        Lazy<ISingleService> single,
        [Qualifier("beta")] Lazy<IMultiService> named,
        Lazy<IComparable> missing)
    {
        Single = single;
        Named = named;
        Missing = missing;
    }

    /// <summary>按类型延迟解析。</summary>
    public Lazy<ISingleService> Single { get; }

    /// <summary>按名称延迟解析。</summary>
    public Lazy<IMultiService>? Named { get; }

    /// <summary>指向未注册类型的延迟解析。</summary>
    public Lazy<IComparable>? Missing { get; }
}
