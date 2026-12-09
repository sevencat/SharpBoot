using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Metadata;

/// <summary>
/// 一个注册的发现来源，用于诊断与差异对比。
/// </summary>
public enum RegistrationSource
{
    /// <summary>由类级组件注解发现。</summary>
    Component = 0,

    /// <summary>由 <c>[@Bean]</c> 方法产出。</summary>
    BeanMethod = 1,

    /// <summary>由 <c>[Import]</c> 或 <c>ImportSelector</c> 引入。</summary>
    Import = 2,

    /// <summary>由 <see cref="IocModule"/> 或代码式注册添加。</summary>
    Module = 3,

    /// <summary>由配置属性绑定产出。</summary>
    ConfigurationProperties = 4,

    /// <summary>由 <c>SharpBoot.imports</c> 清单读到的自动配置类。</summary>
    AutoConfiguration = 5,
}

/// <summary>
/// 组件的元数据描述：扫描阶段的产物，注册阶段的输入。
/// </summary>
/// <remarks>
/// 与 <see cref="BeanRegistration"/> 的分工：本类型保留「注解原始信息 + 注入点 + 条件」，
/// 供引擎做条件求值与注入；<see cref="BeanRegistration"/> 是最终交给容器后端的精简声明。
/// </remarks>
public sealed class ComponentDescriptor
{
    /// <summary>实现类型。工厂方式注册时为工厂返回类型。</summary>
    public required Type ImplementationType { get; init; }

    /// <summary>Bean 名称；为空时按类型名或工厂方法名推导。</summary>
    public string? Name { get; init; }

    /// <summary>发现来源。</summary>
    public RegistrationSource Source { get; init; } = RegistrationSource.Component;

    /// <summary>类级组件注解（含派生注解）；工厂方式注册时为产出它的配置类上的注解。</summary>
    public ComponentAttribute? Component { get; init; }

    /// <summary>对外暴露的服务键集合。</summary>
    public IReadOnlyList<ServiceKey> Services { get; init; } = [];

    /// <summary>解析后的生命周期，已合并全局默认值、类级 <c>[Scope]</c> 与组件注解的声明。</summary>
    public BeanLifetime Lifetime { get; init; } = BeanLifetime.Singleton;

    /// <summary>是否为主候选。</summary>
    public bool IsPrimary { get; init; }

    /// <summary>是否延迟创建（不参与 eager 实例化）。</summary>
    public bool IsLazy { get; init; }

    /// <summary>是否为开放泛型定义。</summary>
    public bool IsOpenGeneric { get; init; }

    /// <summary>注册顺序。值小者更早注册；未标注时由引擎按元数据标记（<c>MetadataToken</c>）保证声明顺序。</summary>
    public int Order { get; init; }

    /// <summary>初始化方法名。</summary>
    public string? InitMethod { get; init; }

    /// <summary>销毁方法名。</summary>
    public string? DestroyMethod { get; init; }

    /// <summary>声明式依赖。</summary>
    public IReadOnlyList<ServiceKey> DependsOn { get; init; } = [];

    /// <summary>需要注入的构造器参数、属性、字段与方法。</summary>
    public IReadOnlyList<InjectionPoint> InjectionPoints { get; init; } = [];

    /// <summary>选定的构造器；工厂方式注册或类型无公开构造器时为 <see langword="null"/>。</summary>
    public ConstructorInfo? Constructor { get; init; }

    /// <summary>需要被调用的 <c>[Autowired]</c> 方法及其参数注入点。</summary>
    public IReadOnlyList<AutowiredMethodDescriptor> AutowiredMethods { get; init; } = [];

    /// <summary>标注 <c>[PostConstruct]</c> 的方法；没有时为 <see langword="null"/>。</summary>
    public MethodInfo? PostConstruct { get; init; }

    /// <summary>标注 <c>[PreDestroy]</c> 的方法；没有时为 <see langword="null"/>。</summary>
    public MethodInfo? PreDestroy { get; init; }

    /// <summary>条件集合，全部满足才注册。</summary>
    public IReadOnlyList<ConditionalAttribute> Conditions { get; init; } = [];

    /// <summary>声明的 profile 集合，为空表示不限制。</summary>
    public IReadOnlyList<ProfileAttribute> Profiles { get; init; } = [];

    /// <summary>生成该 Bean 的工厂方法；类级注册时为 <see langword="null"/>。</summary>
    public MethodInfo? FactoryMethod { get; init; }

    /// <summary>工厂方法所属的配置类型；类级注册时为 <see langword="null"/>。</summary>
    public Type? FactoryDeclaringType { get; init; }

    /// <summary>配置属性绑定的前缀；非绑定产出时为 <see langword="null"/>。</summary>
    public string? ConfigurationPrefix { get; init; }

    /// <summary>配置绑定失败时是否中止启动，来自 <c>[ConfigurationProperties]</c> 的声明，默认 <see langword="true"/>。</summary>
    public bool ConfigurationValidateOnStart { get; init; } = true;

    /// <summary>配置绑定是否忽略未知键，来自 <c>[ConfigurationProperties]</c> 的声明，默认 <see langword="true"/>。</summary>
    public bool ConfigurationIgnoreUnknownFields { get; init; } = true;

    /// <summary>类型上声明的配置源。</summary>
    public IReadOnlyList<PropertySourceAttribute> PropertySources { get; init; } = [];

    /// <summary>切面描述；非切面时为 <see langword="null"/>。</summary>
    public AspectDescriptor? Aspect { get; init; }

    /// <summary>便于诊断的名称，取向 bean 名或类型名。</summary>
    public string DisplayName => Name ?? Component?.Name ?? FactoryMethod?.Name ?? ImplementationType.Name;

    /// <summary>返回便于日志使用的文本表示。</summary>
    /// <returns>形如 <c>SampleService (Singleton) -&gt; Ns.ISampleService</c> 的文本。</returns>
    public override string ToString()
    {
        var services = Services.Count == 0 ? "<none>" : string.Join(", ", Services);
        return $"{DisplayName} ({Lifetime}) -> {services}";
    }
}

/// <summary>
/// 一个 <c>[Autowired]</c> 方法及其参数注入点。
/// </summary>
public sealed class AutowiredMethodDescriptor
{
    /// <summary>被调用的方法。</summary>
    public required MethodInfo Method { get; init; }

    /// <summary>参数注入点，按声明顺序。</summary>
    public IReadOnlyList<InjectionPoint> Parameters { get; init; } = [];

    /// <summary>返回便于日志使用的文本表示。</summary>
    /// <returns>形如 <c>Ns.SampleService.Init(2 params)</c> 的文本。</returns>
    public override string ToString()
        => $"{Method.DeclaringType?.Name}.{Method.Name}({Parameters.Count} params)";
}

/// <summary>
/// 切面元数据：切入点与通知方法。
/// </summary>
public sealed class AspectDescriptor
{
    /// <summary>切面类型。</summary>
    public required Type AspectType { get; init; }

    /// <summary>切面级顺序。</summary>
    public int Order { get; init; }

    /// <summary>切入点声明。</summary>
    public IReadOnlyList<PointcutDescriptor> Pointcuts { get; init; } = [];

    /// <summary>返回便于日志使用的文本表示。</summary>
    /// <returns>形如 <c>Aspect Ns.LogAspect (1 pointcuts)</c> 的文本。</returns>
    public override string ToString()
        => $"Aspect {AspectType.Name} ({Pointcuts.Count} pointcuts)";
}

/// <summary>
/// 一条切入点声明及其对应的一组通知方法。
/// </summary>
public sealed class PointcutDescriptor
{
    /// <summary>切入点特性。</summary>
    public required PointcutAttribute Pointcut { get; init; }

    /// <summary>该切入点在通知链中的顺序，值小者在外层。</summary>
    public int Order { get; init; }

    /// <summary>前置通知。</summary>
    public MethodInfo? Before { get; init; }

    /// <summary>环绕通知。</summary>
    public MethodInfo? Around { get; init; }

    /// <summary>后置通知（finally）。</summary>
    public MethodInfo? After { get; init; }

    /// <summary>返回通知。</summary>
    public MethodInfo? AfterReturning { get; init; }

    /// <summary>异常通知。</summary>
    public MethodInfo? AfterThrowing { get; init; }

    /// <summary>返回便于日志使用的文本表示。</summary>
    /// <returns>切入点表达式本身。</returns>
    public override string ToString() => Pointcut.Expression;
}
