namespace SharpBoot.Attributes;

/// <summary>
/// 声明「本属性是另一个注解属性的别名」，用于组合注解。
/// </summary>
/// <remarks>
/// <para>
/// 典型用法是自定义一个注解，在它上面标注已有的元注解，然后把自身属性映射到元注解的属性上：
/// </para>
/// <code>
/// [Component]
/// public sealed class MyServiceAttribute : Attribute
/// {
///     [AliasFor("Name", Annotation = typeof(ComponentAttribute))]
///     public string? ServiceName { get; set; }
/// }
///
/// [MyService(ServiceName = "orderService")]
/// public sealed class OrderService { }
/// </code>
/// <para>
/// 这样 <c>OrderService</c> 会被当作名为 <c>orderService</c> 的组件注册，
/// 与直接写 <c>[Component(Name = "orderService")]</c> 等价。
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
public sealed class AliasForAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="attribute">目标注解上的属性名，大小写敏感。</param>
    public AliasForAttribute(string attribute)
    {
        Attribute = attribute;
    }

    /// <summary>目标注解上的属性名。</summary>
    public string Attribute { get; }

    /// <summary>
    /// 目标注解类型。为空时在所有元注解中按属性名匹配，可能出现歧义，建议显式指定。
    /// </summary>
    public Type? Annotation { get; set; }

    /// <summary>
    /// 本属性未赋值时用于覆盖目标属性的缺省值。为 <see langword="null"/> 时保留目标注解自身的声明值。
    /// </summary>
    public object? DefaultValue { get; set; }
}
