using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Engine;

namespace SharpBoot.Host;

/// <summary>
/// 把 <see cref="IServiceCollection"/> 映射成 SharpBoot 注册并启动引擎。
/// </summary>
/// <remarks>
/// <para>
/// 本类型同时是 <see cref="IServiceProviderFactory{TContainerBuilder}"/>：
/// Generic Host 与 ASP.NET Core 都通过这个接口替换容器实现，
/// 泛型参数是自家类型，因此公开 API 不会泄漏任何容器厂商类型。
/// </para>
/// <para>
/// 映射规则（`ServiceDescriptor` → <see cref="BeanRegistration"/>）：
/// </para>
/// <list type="bullet">
/// <item><c>Singleton</c>/<c>Scoped</c>/<c>Transient</c> → <c>Singleton</c>/<c>Scoped</c>/<c>Prototype</c>。</item>
/// <item><c>ImplementationInstance</c> → 工厂直接返回该实例。</item>
/// <item><c>ImplementationFactory</c> → 工厂调用用户委托，参数是「当前作用域」的 <see cref="IServiceProvider"/>。</item>
/// <item><c>ImplementationType</c> → 交给激活器按构造器注入创建；<b>属性/字段注入与 <c>[PostConstruct]</c> 不生效</b>
/// （这些能力依赖扫描期元数据，DI 注册的类型没有）。</item>
/// <item>所有映射注册都标记为「延迟创建」：MS.DI 的单例是首次解析才创建，
/// 不能因为 SharpBoot 默认 eager 而在注册时就把它们全造出来。</item>
/// </list>
/// <para>
/// 同名多注册（同一 <c>ServiceType</c> 有多个描述符）时，<c>GetService&lt;T&gt;()</c> 返回<b>最后一个</b>，
/// 与 MS.DI 一致；<c>GetService&lt;IEnumerable&lt;T&gt;&gt;()</c> 按注册顺序返回全部。
/// 「最后注册」通过一个内部名称键实现，因此不会为同一条注册创建两个实例。
/// </para>
/// </remarks>
public sealed class SharpBootContainerBuilder : IServiceProviderFactory<SharpBootContainerBuilder>
{
    /// <summary>内部使用的「最后注册」名称键前缀，含不可打印字符以免与用户名称冲突。</summary>
    internal const string LastRegistrationName = "\u0001sdi-last";

    private readonly IServiceCollection _services;
    private readonly SharpBootBuilder _sharpBoot = new();
    private bool _built;

    /// <summary>创建实例。</summary>
    /// <param name="services">宿主或用户构造的服务集合。</param>
    public SharpBootContainerBuilder(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;

        // DI 来源的注册不需要程序集扫描，显式放开「零扫描」限制。
        _sharpBoot.AllowEmptyScan();
    }

    /// <summary>引擎启动构建器，用于追加扫描范围、配置源、模块等。</summary>
    public SharpBootBuilder SharpBoot => _sharpBoot;

    /// <summary>设置容器后端。</summary>
    /// <param name="factory">后端工厂，接收引擎构造的激活器。</param>
    /// <returns>本实例，便于链式调用。</returns>
    public SharpBootContainerBuilder UseBackend(Func<IBeanActivator, IContainerBackend> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _sharpBoot.UseBackend(factory);
        return this;
    }

    /// <summary>配置引擎启动构建器。</summary>
    /// <param name="configure">配置委托。</param>
    /// <returns>本实例，便于链式调用。</returns>
    public SharpBootContainerBuilder Configure(Action<SharpBootBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_sharpBoot);
        return this;
    }

    /// <summary>映射全部描述符并启动容器。</summary>
    /// <returns>根服务提供者，负责整个应用的关闭。</returns>
    /// <exception cref="InvalidOperationException">没有配置容器后端，或重复构建。</exception>
    public IServiceProvider Build()
    {
        ObjectDisposedException.ThrowIf(_built, this);

        var index = SharpBootServiceIndex.Create(_services);

        // 用一个模块把映射结果交给引擎：模块在「阶段一 A」执行，
        // 因此 DI 注册对后续扫描组件的条件装配同样可见。
        _sharpBoot.AddModule(new DescriptorModule(SharpBootServiceIndex.Map(_services, index)));

        var application = _sharpBoot.Build();
        _built = true;

        return new SharpBootServiceProvider(application, index, ownsApplication: true);
    }

    /// <inheritdoc />
    /// <remarks>宿主会把已收集的服务集合交给本方法，返回的构建器由宿主后续调用 <see cref="CreateServiceProvider"/>。</remarks>
    public SharpBootContainerBuilder CreateBuilder(IServiceCollection services)
        => new(services);

    /// <inheritdoc />
    public IServiceProvider CreateServiceProvider(SharpBootContainerBuilder containerBuilder)
    {
        ArgumentNullException.ThrowIfNull(containerBuilder);
        return containerBuilder.Build();
    }

    /// <summary>把一批注册交给引擎的模块。</summary>
    private sealed class DescriptorModule : IocModule
    {
        private readonly IReadOnlyList<BeanRegistration> _registrations;

        internal DescriptorModule(IReadOnlyList<BeanRegistration> registrations)
            => _registrations = registrations;

        public override void Configure(IRegistrationContext context)
        {
            foreach (var registration in _registrations)
            {
                context.Add(registration);
            }
        }
    }
}
