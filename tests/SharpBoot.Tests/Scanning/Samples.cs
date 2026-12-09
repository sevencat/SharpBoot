using SharpBoot.Attributes;
using SharpBoot.Abstractions;

namespace SharpBoot.Tests.Scanning.Samples;

/// <summary>示例接口。</summary>
public interface IClock
{
    /// <summary>当前时间。</summary>
    DateTimeOffset Now { get; }
}

/// <summary>示例实现，用于验证接口与名称服务推导。</summary>
[Service]
public sealed class SystemClock : IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.UnixEpoch;
}

/// <summary>示例基类，用于验证基类服务推导。</summary>
public abstract class RepositoryBase
{
    /// <summary>基类标记。</summary>
    public string Marker => nameof(RepositoryBase);
}

/// <summary>示例仓储，同时暴露自身、接口与基类。</summary>
[Repository("orderRepo")]
[Scope(BeanLifetime.Scoped)]
public sealed class OrderRepository : RepositoryBase, IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.UnixEpoch;
}

/// <summary>带多种注入点的示例。</summary>
[Component]
public sealed class InjectionSample
{
    /// <summary>创建实例。</summary>
    /// <param name="clock">构造器注入。</param>
    /// <param name="name">配置注入。</param>
    public InjectionSample(
        [Qualifier("orderRepo")] IClock clock,
        [Value("${app.name:demo}")] string name)
    {
        Clock = clock;
        Name = name;
    }

    /// <summary>构造器注入的目标。</summary>
    public IClock Clock { get; }

    /// <summary>配置注入的目标。</summary>
    public string Name { get; }

    /// <summary>属性注入。</summary>
    [Autowired]
    public IClock? Secondary { get; set; }

    /// <summary>字段注入（非公开）。</summary>
    [Autowired(Required = false)]
    internal IClock? Tertiary = null;

    /// <summary>只读属性，注入应被忽略。</summary>
    [Autowired]
    public IClock ReadOnly => Clock;

    /// <summary>配置注入属性。</summary>
    [Value("${app.port:8080}")]
    public int Port { get; set; }
}

/// <summary>延迟注册的示例。</summary>
[Service]
[Lazy]
[Primary]
public sealed class PrimaryClock : IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.UnixEpoch;
}

/// <summary>配置类，用于验证 <c>[@Bean]</c> 方法。</summary>
[Configuration]
public sealed class SampleConfiguration
{
    /// <summary>产出一个同步 Bean。</summary>
    /// <returns>实例。</returns>
    [Bean("manual")]
    [Order(5)]
    public IClock ManualClock() => new ManualClock();

    /// <summary>产出一个异步 Bean，用于验证解包。</summary>
    /// <returns>实例。</returns>
    [Bean]
    [Scope(BeanLifetime.Prototype)]
    public Task<IClock> AsyncClock() => Task.FromResult<IClock>(new ManualClock());

    /// <summary>返回 void，应被忽略。</summary>
    [Bean]
    public void Invalid()
    {
    }
}

/// <summary>被 <c>[@Bean]</c> 与 <c>[Import]</c> 使用的手写实现。</summary>
public sealed class ManualClock : IClock
{
    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.UnixEpoch;
}

/// <summary>没有组件注解、仅通过 Import 引入的类型。</summary>
public sealed class ImportedService
{
    /// <summary>实例标记。</summary>
    public string Marker => nameof(ImportedService);
}

/// <summary>按条件导入。</summary>
public sealed class SampleImportSelector : IImportSelector
{
    /// <inheritdoc />
    public IReadOnlyList<Type> SelectImports(Type importingType) => [typeof(ImportedService)];
}

/// <summary>通过 Import 与 ImportSelector 引入组件。</summary>
[Component]
[Import(typeof(ImportedService))]
[Import(typeof(SampleImportSelector))]
public sealed class ImportingHost
{
}

/// <summary>与 <see cref="DupA"/> 名称冲突。</summary>
[Component("duplicated")]
public sealed class DupA
{
}

/// <summary>与 <see cref="DupA"/> 名称冲突。</summary>
[Component("duplicated")]
public sealed class DupB
{
}

/// <summary>仅在生产 profile 下注册。</summary>
[Component]
[Profile("prod")]
public sealed class ProdOnlyService
{
}

/// <summary>示例切面。</summary>
[Aspect(Order = 1)]
[Component]
public sealed class SampleAspect
{
    /// <summary>切入点声明。</summary>
    [Pointcut("execution(* SharpBoot.Tests.Scanning.Samples.*Service.*(..))")]
    [Order(2)]
    public void Track()
    {
    }

    /// <summary>前置通知。</summary>
    [Before]
    public void OnBefore()
    {
    }

    /// <summary>环绕通知。</summary>
    [Around]
    public void OnAround()
    {
    }
}

/// <summary>顺序靠后的组件。</summary>
[Component]
[Order(10)]
public sealed class LateComponent
{
}

/// <summary>顺序靠前的组件。</summary>
[Component]
[Order(-10)]
public sealed class EarlyComponent
{
}
