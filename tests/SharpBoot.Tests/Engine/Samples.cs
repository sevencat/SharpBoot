using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Engine.Samples;

/// <summary>唯一实现的服务，用于按类型注入。</summary>
public interface ISingleService
{
    /// <summary>实例标识。</summary>
    string Id { get; }
}

/// <summary><see cref="ISingleService"/> 的唯一实现。</summary>
[Component]
public sealed class SingleService : ISingleService
{
    /// <inheritdoc />
    public string Id => nameof(SingleService);
}

/// <summary>多实现的服务，用于按名称与集合注入。</summary>
public interface IMultiService
{
    /// <summary>实例标识。</summary>
    string Id { get; }
}

/// <summary>多实现之一。</summary>
[Service("alpha")]
public sealed class AlphaService : IMultiService
{
    /// <inheritdoc />
    public string Id => "alpha";
}

/// <summary>多实现之二。</summary>
[Service("beta")]
public sealed class BetaService : IMultiService
{
    /// <inheritdoc />
    public string Id => "beta";
}

/// <summary>覆盖构造器注入、属性注入、字段注入与注入方法。</summary>
[Component]
public sealed class Consumer
{
    /// <summary>创建实例。</summary>
    /// <param name="multi">按名称注入。</param>
    /// <param name="name">配置注入。</param>
    public Consumer([Qualifier("alpha")] IMultiService multi, [Value("${app.name:demo}")] string name)
    {
        Multi = multi;
        Name = name;
    }

    /// <summary>构造器注入结果。</summary>
    public IMultiService Multi { get; }

    /// <summary>配置注入结果。</summary>
    public string Name { get; }

    /// <summary>按类型注入的属性。</summary>
    [Autowired]
    public ISingleService? Single { get; set; }

    /// <summary>按名称注入的非公开字段。</summary>
    [Resource("beta")]
    internal IMultiService? MultiField = null;

    /// <summary>带缺省值的配置注入。</summary>
    [Value("${app.port:1234}")]
    public int Port { get; set; }

    /// <summary>由注入方法赋值。</summary>
    public ISingleService? FromMethod { get; private set; }

    /// <summary>延迟解析。</summary>
    [Autowired]
    public Lazy<ISingleService>? LazySingle { get; set; }

    /// <summary>工厂式解析。</summary>
    [Autowired]
    public ObjectFactory<ISingleService>? Factory { get; set; }

    /// <summary>集合注入。</summary>
    [Autowired]
    public IEnumerable<IMultiService>? AllMulti { get; set; }

    /// <summary>非必填且解析不唯一时注入 null。</summary>
    [Autowired(Required = false)]
    public IMultiService? Ambiguous { get; set; }

    /// <summary>注入方法。</summary>
    /// <param name="single">注入参数。</param>
    [Autowired]
    public void Configure(ISingleService single) => FromMethod = single;
}

/// <summary>属性注入形成的环。标 Lazy 是为了不参与单例预实例化（构造时必然失败）。</summary>
[Component]
[Lazy]
public sealed class PropertyCycleA
{
    /// <summary>指向 B。</summary>
    [Autowired]
    public PropertyCycleB? B { get; set; }
}

/// <summary>属性注入形成的环。标 Lazy 是为了不参与单例预实例化。</summary>
[Component]
[Lazy]
public sealed class PropertyCycleB
{
    /// <summary>指向 A。</summary>
    [Autowired]
    public PropertyCycleA? A { get; set; }
}

/// <summary>构造器注入形成的环的左侧。标 Lazy 是为了不参与单例预实例化。</summary>
[Component]
[Lazy]
public sealed class CtorCycleA
{
    /// <summary>创建实例。</summary>
    /// <param name="b">依赖。</param>
    public CtorCycleA(CtorCycleB b)
    {
        B = b;
    }

    /// <summary>依赖。</summary>
    public CtorCycleB B { get; }
}

/// <summary>构造器注入形成的环的右侧。标 Lazy 是为了不参与单例预实例化。</summary>
[Component]
[Lazy]
public sealed class CtorCycleB
{
    /// <summary>创建实例。</summary>
    /// <param name="a">依赖。</param>
    public CtorCycleB(CtorCycleA a)
    {
        A = a;
    }

    /// <summary>依赖。</summary>
    public CtorCycleA A { get; }
}

/// <summary>缺失依赖的组件。标 Lazy 是为了不参与单例预实例化。</summary>
[Component]
[Lazy]
public sealed class NeedsMissing
{
    /// <summary>创建实例。</summary>
    /// <param name="missing">未注册的类型。</param>
    public NeedsMissing(IComparable missing)
    {
        Missing = missing;
    }

    /// <summary>依赖。</summary>
    public IComparable Missing { get; }
}

/// <summary>仅由 <c>[@Bean]</c> 产出的服务，避免污染多实现服务的候选集合。</summary>
public interface IProducedService
{
    /// <summary>实例标识。</summary>
    string Id { get; }
}

/// <summary>带 <c>[@Bean]</c> 方法的配置类。</summary>
[Configuration]
public sealed class BeanConfiguration
{
    /// <summary>产出一个具名服务。</summary>
    /// <returns>实例。</returns>
    [Bean("fromMethod")]
    public IProducedService Produce() => new ProducedService();
}

/// <summary><see cref="IProducedService"/> 的实现。</summary>
public sealed class ProducedService : IProducedService
{
    /// <inheritdoc />
    public string Id => "produced";
}

/// <summary>产出可释放实例的配置类。</summary>
public sealed class DisposableProduct : IDisposable
{
    /// <summary>是否已释放。</summary>
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}
