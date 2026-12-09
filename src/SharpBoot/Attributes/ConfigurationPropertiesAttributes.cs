namespace SharpBoot.Attributes;

/// <summary>
/// 把配置按前缀绑定到强类型对象，并注册为单例。
/// </summary>
/// <remarks>
/// 与 Spring 一致：标了本注解的类型不需要再标 <see cref="ComponentAttribute"/>，
/// 由配置绑定流程直接注册。绑定实现见 sharpboot-272972.7。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ConfigurationPropertiesAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="prefix">配置前缀，例如 <c>app.storage</c>。</param>
    public ConfigurationPropertiesAttribute(string prefix)
    {
        Prefix = prefix;
    }

    /// <summary>配置前缀。</summary>
    public string Prefix { get; }

    /// <summary>绑定失败或缺少必填项时是否报错，默认 <see langword="true"/>。</summary>
    public bool ValidateOnStart { get; set; } = true;

    /// <summary>
    /// 是否忽略绑定过程中无法识别的配置键。默认 <see langword="false"/>（严格模式）。
    /// </summary>
    public bool IgnoreUnknownFields { get; set; }
}

/// <summary>
/// 在配置类上声明要绑定哪些强类型配置对象。
/// </summary>
/// <remarks>
/// 用于显式列出目标类型，无需让这些类型出现在扫描范围内。
/// 与 <see cref="ConfigurationPropertiesScanAttribute"/> 二选一或同时使用。
/// </remarks>
/// <example>
/// <code>
/// [Configuration]
/// [EnableConfigurationProperties(typeof(StorageOptions), typeof(CacheOptions))]
/// public sealed class AppConfiguration { }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class EnableConfigurationPropertiesAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    /// <param name="types">要绑定的配置类型，这些类型上应带 <see cref="ConfigurationPropertiesAttribute"/>。</param>
    public EnableConfigurationPropertiesAttribute(params Type[] types)
    {
        Types = types ?? [];
    }

    /// <summary>要绑定的配置类型。</summary>
    public Type[] Types { get; }
}

/// <summary>
/// 按命名空间扫描带 <see cref="ConfigurationPropertiesAttribute"/> 的类型并绑定。
/// </summary>
/// <remarks>与程序集扫描一样依赖反射，NativeAOT 场景请改用 <see cref="EnableConfigurationPropertiesAttribute"/>。</remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ConfigurationPropertiesScanAttribute : Attribute
{
    /// <summary>创建实例，扫描标注类型所在程序集。</summary>
    public ConfigurationPropertiesScanAttribute()
    {
        BasePackages = [];
    }

    /// <summary>创建实例。</summary>
    /// <param name="basePackages">要扫描的命名空间前缀。</param>
    public ConfigurationPropertiesScanAttribute(params string[] basePackages)
    {
        BasePackages = basePackages ?? [];
    }

    /// <summary>要扫描的命名空间前缀；为空表示不限定命名空间。</summary>
    public string[] BasePackages { get; }

    /// <summary>用作程序集定位的标记类型；为空时取标注本注解的类型所在程序集。</summary>
    public Type[] MarkerTypes { get; set; } = [];
}

/// <summary>
/// 声明配置类型走构造器绑定，而不是属性赋值。
/// </summary>
/// <remarks>
/// 标在类型或构造器上。使用构造器绑定时，配置类型本身不参与依赖注入的属性注入，
/// 所有值都来自配置源；构造器参数名对应配置键。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Constructor, AllowMultiple = false, Inherited = true)]
public sealed class ConstructorBindingAttribute : Attribute
{
}
