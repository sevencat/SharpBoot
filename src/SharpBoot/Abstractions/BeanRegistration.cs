namespace SharpBoot.Abstractions;

/// <summary>
/// 创建 Bean 实例的工厂方法，用于 <c>@Bean</c> 方法与代码式注册。
/// </summary>
/// <param name="context">当前激活上下文，可据此解析其它依赖。</param>
/// <returns>已创建（尚未执行注入与生命周期回调）的实例。</returns>
public delegate object BeanFactoryDelegate(IActivationContext context);

/// <summary>
/// 一条注册声明，是引擎交给容器后端的唯一输入。
/// </summary>
/// <remarks>
/// 该类型刻意保持「不可变的声明式数据」，不携带任何条件求值或反射结果；
/// 条件、扫描与注入点的解析属于引擎职责，结果通过本类型表达。
/// </remarks>
public sealed class BeanRegistration
{
    /// <summary>实现类型；使用工厂方式注册时为工厂返回的声明类型。</summary>
    public required Type ImplementationType { get; init; }

    /// <summary>
    /// 引擎侧的组件元数据，供 <see cref="IBeanActivator"/> 读取注入点与生命周期方法。
    /// </summary>
    /// <remarks>
    /// 容器后端应忽略该属性；它只用于把「扫描结果」传到激活阶段，避免二次反射。
    /// 通过 <see cref="IocModule"/> 手工登记且无元数据时为 <see langword="null"/>。
    /// </remarks>
    public Metadata.ComponentDescriptor? Descriptor { get; init; }

    /// <summary>对外暴露的服务集合，决定容器中可以按哪些类型或名称解析到本 Bean。</summary>
    public IReadOnlyList<ServiceKey> Services { get; init; } = [];

    /// <summary>生命周期，默认 <see cref="BeanLifetime.Singleton"/>。</summary>
    public BeanLifetime Lifetime { get; init; } = BeanLifetime.Singleton;

    /// <summary>是否为主候选。同类型多候选且未指定名称时优先解析到主候选。</summary>
    public bool IsPrimary { get; init; }

    /// <summary>是否为延迟创建。为 <see langword="true"/> 时不参与容器构建后的 eager 实例化。</summary>
    public bool IsLazy { get; init; }

    /// <summary>是否为开放泛型定义（如 <c>Repository&lt;&gt;</c>）。</summary>
    public bool IsOpenGeneric { get; init; }

    /// <summary>初始化方法名；为 <see langword="null"/> 表示无。</summary>
    public string? InitMethod { get; init; }

    /// <summary>销毁方法名；为 <see langword="null"/> 表示无。</summary>
    public string? DestroyMethod { get; init; }

    /// <summary>声明式依赖：这些服务必须先于本 Bean 完成实例化。</summary>
    public IReadOnlyList<ServiceKey> DependsOn { get; init; } = [];

    /// <summary>工厂方法；为 <see langword="null"/> 时表示按构造函数创建。</summary>
    public BeanFactoryDelegate? Factory { get; init; }

    /// <summary>
    /// 便于诊断的名称（通常取自 bean 名或类型名）。不参与解析，仅用于日志与异常消息。
    /// </summary>
    public string? DiagnosticName { get; init; }

    /// <summary>返回便于诊断使用的文本表示。</summary>
    /// <returns>形如 <c>SampleService -> Ns.ISampleService#main (Singleton)</c> 的文本。</returns>
    public override string ToString()
    {
        var services = Services.Count == 0
            ? "<none>"
            : string.Join(", ", Services);
        return $"{DiagnosticName ?? ImplementationType.FullName} -> {services} ({Lifetime})";
    }
}
