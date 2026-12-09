using SharpBoot.Abstractions;

namespace SharpBoot.Attributes;

/// <summary>
/// 把方法的返回值注册为 Bean。方法所在的类应标注 <see cref="ConfigurationAttribute"/>。
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class BeanAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    public BeanAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public BeanAttribute(string name)
    {
        Name = name;
    }

    /// <summary>Bean 名称。为 <see langword="null"/> 时取方法名。</summary>
    public string? Name { get; set; }

    /// <summary>生命周期，默认 <see cref="BeanLifetime.Singleton"/>。</summary>
    public BeanLifetime Lifetime { get; set; } = BeanLifetime.Singleton;

    /// <summary>初始化方法名。</summary>
    public string? InitMethod { get; set; }

    /// <summary>销毁方法名。</summary>
    public string? DestroyMethod { get; set; }

    /// <summary>
    /// 对外暴露的服务类型。为空时取方法返回类型（<c>Task&lt;T&gt;</c> 取 <c>T</c>）。
    /// </summary>
    public Type[]? Services { get; set; }

    /// <summary>对应的服务名称集合，与 <see cref="Services"/> 一一对应；未设置时使用 <see cref="Name"/>。</summary>
    public string[]? ServiceNames { get; set; }
}

/// <summary>
/// 导入组件：直接列出类型，或列出实现了 <see cref="IImportSelector"/> 的类型由其在注册期决定导入内容。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ImportAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="types">要导入的类型。</param>
    public ImportAttribute(params Type[] types)
    {
        Types = types ?? [];
    }

    /// <summary>要导入的类型。</summary>
    public Type[] Types { get; }
}

/// <summary>
/// 在注册期动态决定要导入哪些类型。实现类必须有无参构造，且不能依赖容器注入。
/// </summary>
public interface IImportSelector
{
    /// <summary>返回要导入的类型集合。</summary>
    /// <param name="importingType">标注 <see cref="ImportAttribute"/> 的类型。</param>
    /// <returns>要导入的类型。</returns>
    IReadOnlyList<Type> SelectImports(Type importingType);
}

/// <summary>
/// 在注册期直接向容器登记组件，用于无法用「类型列表」表达的动态注册。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="IImportSelector"/> 的分工：选择器只返回类型，本接口可以拿到
/// <see cref="Abstractions.IRegistrationContext"/> 做任意登记（含实例、工厂方法与条件判断）。
/// </para>
/// <para>
/// 实现类必须有无参构造；因为它在注册阶段实例化，此时容器尚未构建，不能用构造注入。
/// 需要容器内服务时应通过 <see cref="Abstractions.IRegistrationContext"/> 的注册表查询能力判断。
/// </para>
/// </remarks>
public interface IImportBeanDefinitionRegistrar
{
    /// <summary>执行登记。</summary>
    /// <param name="context">注册上下文。</param>
    /// <param name="importingType">标注 <see cref="ImportAttribute"/> 的类型。</param>
    void RegisterBeanDefinitions(Abstractions.IRegistrationContext context, Type importingType);
}

/// <summary>
/// 声明组件扫描范围。标注后引擎只扫描指定范围，不再依赖全局程序集列表。
/// </summary>
/// <remarks>
/// 程序集扫描与 NativeAOT 存在根本冲突（裁剪器看不到反射发现的类型）。
/// AOT 场景应改用显式注册清单，见 docs/decisions.md §10。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ComponentScanAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="markerTypes">用作程序集定位的标记类型，扫描这些类型所在程序集。</param>
    public ComponentScanAttribute(params Type[] markerTypes)
    {
        MarkerTypes = markerTypes ?? [];
    }

    /// <summary>用作程序集定位的标记类型。</summary>
    public Type[] MarkerTypes { get; }

    /// <summary>限定扫描的命名空间前缀。为空表示不限定。</summary>
    public string[]? Namespaces { get; set; }

    /// <summary>是否连同标记类型所在程序集引用的程序集一起扫描，默认 <see langword="false"/>。</summary>
    public bool IncludeReferencedAssemblies { get; set; }
}

/// <summary>
/// 指定 Bean 的生命周期，覆盖全局默认值。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ScopeAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="lifetime">生命周期。</param>
    public ScopeAttribute(BeanLifetime lifetime)
    {
        Lifetime = lifetime;
    }

    /// <summary>生命周期。</summary>
    public BeanLifetime Lifetime { get; }
}

/// <summary>
/// 标记同类型多候选中的首选。未指定名称解析时优先取主候选。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class PrimaryAttribute : Attribute
{
}

/// <summary>
/// 声明式依赖：本 Bean 创建前，这些组件必须先完成实例化。
/// </summary>
/// <remarks>
/// 依赖缺失不会导致启动失败，只会在诊断中记录一条警告；这与「依赖注入」不同，
/// 它只影响实例化顺序，不注入任何成员。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class DependsOnAttribute : Attribute
{
    /// <summary>创建实例，按名称声明依赖。</summary>
    /// <param name="names">依赖的 Bean 名称。</param>
    public DependsOnAttribute(params string[] names)
    {
        Names = names ?? [];
    }

    /// <summary>创建实例，按类型声明依赖。</summary>
    /// <param name="type">依赖类型。</param>
    /// <param name="moreTypes">其余依赖类型。</param>
    public DependsOnAttribute(Type type, params Type[] moreTypes)
    {
        ArgumentNullException.ThrowIfNull(type);
        var types = new Type[moreTypes.Length + 1];
        types[0] = type;
        moreTypes.CopyTo(types, 1);
        Types = types;
    }

    /// <summary>按名称声明的依赖。</summary>
    public string[] Names { get; } = [];

    /// <summary>按类型声明的依赖。</summary>
    public Type[] Types { get; } = [];
}

/// <summary>
/// 指定注册顺序与通知链顺序。值小者注册更早、在通知链中更靠外层。
/// </summary>
/// <remarks>未标注时顺序按元数据标记（<c>MetadataToken</c>）保持源码声明顺序。</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class OrderAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="order">顺序值。</param>
    public OrderAttribute(int order)
    {
        Order = order;
    }

    /// <summary>顺序值。</summary>
    public int Order { get; }
}

/// <summary>
/// 标记组件为延迟创建：不参与容器构建后的 eager 实例化。
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Parameter
    | AttributeTargets.Property | AttributeTargets.Field,
    AllowMultiple = false,
    Inherited = true)]
public sealed class LazyAttribute : Attribute
{
}

/// <summary>
/// 限定仅当指定 profile 激活时才注册该组件。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ProfileAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="profiles">profile 名称，命中任一即生效。</param>
    public ProfileAttribute(params string[] profiles)
    {
        Profiles = profiles ?? [];
    }

    /// <summary>profile 名称集合，命中任一即生效。</summary>
    public string[] Profiles { get; }

    /// <summary>取反：仅当这些 profile 都未激活时生效。</summary>
    public bool Negate { get; set; }
}
