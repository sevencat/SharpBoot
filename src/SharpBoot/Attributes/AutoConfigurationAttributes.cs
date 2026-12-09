namespace SharpBoot.Attributes;

/// <summary>
/// 标记一个类为自动配置类。与 <see cref="ConfigurationAttribute"/> 的区别是**注册时机与发现方式**。
/// </summary>
/// <remarks>
/// <para>
/// 自动配置类有三个特殊约定：
/// </para>
/// <list type="number">
/// <item>只能通过 <c>SharpBoot.imports</c> 资源清单注册，<b>不会被组件扫描发现</b>。
/// 这是刻意设计：自动配置的条件通常很宽（例如「没有就补一个」），被误扫会破坏顺序语义。</item>
/// <item>注册阶段在全部用户配置之后，因此 <c>[ConditionalOnMissingBean]</c> 能正确判断
/// 「用户是否已经自己定义了」，从而实现「默认实现 + 用户覆盖」。</item>
/// <item>彼此之间按 <c>before</c>/<c>after</c> 与 <see cref="OrderAttribute"/> 排序，
/// 不依赖程序集内的类型顺序。</item>
/// </list>
/// <example>
/// <code>
/// [AutoConfiguration]
/// [ConditionalOnClass(TypeNames = ["SharpBoot.Caching.ICache"])]
/// public sealed class CacheAutoConfiguration
/// {
///     [Bean]
///     [ConditionalOnMissingBean(Types = new[] { typeof(ICache) })]
///     public ICache DefaultCache() => new MemoryCache();
/// }
/// </code>
/// </example>
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AutoConfigurationAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    public AutoConfigurationAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">配置类名称，参与诊断输出。</param>
    public AutoConfigurationAttribute(string name)
    {
        Name = name;
    }

    /// <summary>配置类名称，用于诊断与 <c>before</c>/<c>after</c> 的字符串引用。</summary>
    public string? Name { get; set; }

    /// <summary>
    /// 本自动配置必须在这些类之前注册。可用类型引用或类名。
    /// </summary>
    /// <remarks>类型仅用于声明的可读性，实际排序按类型的完整名称进行。</remarks>
    public Type[] Before { get; set; } = [];

    /// <summary>
    /// 本自动配置必须在这些类之后注册。可用类型引用或类名。
    /// </summary>
    public Type[] After { get; set; } = [];

    /// <summary>
    /// 本类是否允许被组件扫描发现。默认 <see langword="false"/>。
    /// </summary>
    /// <remarks>仅供测试与特殊场景使用；生产代码不要打开。</remarks>
    public bool Scannable { get; set; }
}

/// <summary>
/// 声明本自动配置必须在指定类之前注册。与 <see cref="AutoConfigurationAttribute.Before"/> 等价，
/// 用于把顺序声明与自动配置注解分开。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class AutoConfigureBeforeAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="types">必须在这些类之前。</param>
    public AutoConfigureBeforeAttribute(params Type[] types)
    {
        Types = types ?? [];
    }

    /// <summary>必须在这些类之前。</summary>
    public Type[] Types { get; }

    /// <summary>以类名声明（用于引用不直接可见的程序集里的类型）。</summary>
    public string[] Names { get; set; } = [];
}

/// <summary>
/// 声明本自动配置必须在指定类之后注册。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class AutoConfigureAfterAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="types">必须在这些类之后。</param>
    public AutoConfigureAfterAttribute(params Type[] types)
    {
        Types = types ?? [];
    }

    /// <summary>必须在这些类之后。</summary>
    public Type[] Types { get; }

    /// <summary>以类名声明。</summary>
    public string[] Names { get; set; } = [];
}

/// <summary>
/// 自动配置整体的排序权重。值小者更早注册，作用优先于 <c>before</c>/<c>after</c>。
/// </summary>
/// <remarks>
/// 与 <see cref="OrderAttribute"/> 的区别：<c>[Order]</c> 影响同类组件的注册顺序，
/// 本注解只影响自动配置之间的先后。两者同时存在时先按本注解分组，再按 <c>before</c>/<c>after</c> 排。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AutoConfigureOrderAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="order">排序权重。</param>
    public AutoConfigureOrderAttribute(int order)
    {
        Order = order;
    }

    /// <summary>排序权重。</summary>
    public int Order { get; }
}
