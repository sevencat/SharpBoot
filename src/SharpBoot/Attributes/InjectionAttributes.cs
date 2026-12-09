namespace SharpBoot.Attributes;

/// <summary>
/// 标记需要注入的构造器、属性、字段或方法（Spring 风格）。
/// </summary>
/// <remarks>
/// <para>
/// 构造器上标 <see cref="AutowiredAttribute"/> 表示唯一候选；多个标注由引擎在注册期报错。
/// 属性与字段注入不要求公开，但要求可写。
/// </para>
/// <para>
/// 与 <see cref="InjectAttribute"/>、<see cref="ResourceAttribute"/> 语义等价，
/// 三者可混用；优先按名称注入时用 <see cref="QualifierAttribute"/> 或 <see cref="NamedAttribute"/> 限定。
/// </para>
/// </remarks>
[AttributeUsage(
    AttributeTargets.Constructor | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true)]
public sealed class AutowiredAttribute : Attribute
{
    /// <summary>创建实例，默认必填。</summary>
    public AutowiredAttribute()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="required">为 <see langword="false"/> 时解析失败不报错，注入 <see langword="null"/>。</param>
    public AutowiredAttribute(bool required)
    {
        Required = required;
    }

    /// <summary>解析失败时是否报错，默认 <see langword="true"/>。</summary>
    public bool Required { get; set; } = true;
}

/// <summary>
/// JSR-330 标准的注入标记，语义与 <see cref="AutowiredAttribute"/> 相同。
/// </summary>
/// <remarks>供只认 JSR-330 的第三方库与团队约定使用。</remarks>
[AttributeUsage(
    AttributeTargets.Constructor | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true)]
public sealed class InjectAttribute : Attribute
{
    /// <summary>创建实例，默认必填。</summary>
    public InjectAttribute()
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="required">为 <see langword="false"/> 时解析失败不报错。</param>
    public InjectAttribute(bool required)
    {
        Required = required;
    }

    /// <summary>解析失败时是否报错，默认 <see langword="true"/>。</summary>
    public bool Required { get; set; } = true;
}

/// <summary>
/// JSR-250 的注入标记：默认按名称注入，等价于「<see cref="AutowiredAttribute"/> + <see cref="QualifierAttribute"/>」。
/// </summary>
/// <remarks>
/// <para>
/// 名称为空时按类型注入；只给出类型时按类型注入；名称与类型都给时按名称匹配，并要求其服务类型兼容。
/// </para>
/// <para>
/// 与 Spring 一致：字段名或属性名会作为默认名称。若显式给了 <see cref="Name"/>，以显式值为准。
/// </para>
/// </remarks>
[AttributeUsage(
    AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true)]
public sealed class ResourceAttribute : Attribute
{
    /// <summary>创建实例，按名称注入（名称取成员名）。</summary>
    public ResourceAttribute()
    {
    }

    /// <summary>创建实例，按指定名称注入。</summary>
    /// <param name="name">Bean 名称。</param>
    public ResourceAttribute(string name)
    {
        Name = name;
    }

    /// <summary>Bean 名称；为空时取成员名。</summary>
    public string? Name { get; set; }

    /// <summary>服务类型；为空时取成员类型。</summary>
    public Type? Type { get; set; }

    /// <summary>解析失败时是否报错，默认 <see langword="true"/>。</summary>
    public bool Required { get; set; } = true;
}

/// <summary>
/// 按名称限定注入目标，对应 Spring 的 <c>@Qualifier</c>。
/// </summary>
[AttributeUsage(
    AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field,
    AllowMultiple = false,
    Inherited = true)]
public sealed class QualifierAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public QualifierAttribute(string name)
    {
        Name = name;
    }

    /// <summary>Bean 名称。</summary>
    public string Name { get; }
}

/// <summary>
/// JSR-330 的名称限定，作用与 <see cref="QualifierAttribute"/> 相同。
/// </summary>
[AttributeUsage(
    AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Class,
    AllowMultiple = false,
    Inherited = true)]
public sealed class NamedAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="value">Bean 名称。</param>
    public NamedAttribute(string value)
    {
        Value = value;
    }

    /// <summary>Bean 名称。</summary>
    public string Value { get; }
}

/// <summary>
/// 在依赖注入完成后调用该方法。一个类只允许一个 <see cref="PostConstructAttribute"/> 方法。
/// </summary>
/// <remarks>方法必须无参；返回值忽略，允许 <c>void</c>、<c>Task</c> 或 <c>ValueTask</c>。</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class PostConstructAttribute : Attribute
{
}

/// <summary>
/// 在容器释放前调用该方法。注意拼写是 <c>PreDestroy</c>，不是某些旧库里的 <c>PreDestory</c>。
/// </summary>
/// <remarks>方法必须无参；返回值忽略，允许 <c>void</c>、<c>Task</c> 或 <c>ValueTask</c>。</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class PreDestroyAttribute : Attribute
{
}
