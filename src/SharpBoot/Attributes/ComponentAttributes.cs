using SharpBoot.Abstractions;

namespace SharpBoot.Attributes;

/// <summary>
/// 把一个类标记为容器管理的组件。其余组件类注解都是本注解的语义别名。
/// </summary>
/// <remarks>
/// 引擎只按「是否继承自 <see cref="ComponentAttribute"/>」统一识别组件，
/// 因此 <see cref="ServiceAttribute"/> 这类派生注解不会引入额外语义，只用于表达意图。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class ComponentAttribute : Attribute
{
    /// <summary>创建实例。</summary>
    public ComponentAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称，用于 <c>@Qualifier</c> 按名注入。</param>
    public ComponentAttribute(string name)
    {
        Name = name;
    }

    /// <summary>Bean 名称。为 <see langword="null"/> 时由引擎按类型名推导（首字母小写）。</summary>
    public string? Name { get; set; }

    /// <summary>生命周期，默认 <see cref="BeanLifetime.Singleton"/>，对齐 Spring。</summary>
    public BeanLifetime Lifetime { get; set; } = BeanLifetime.Singleton;

    /// <summary>初始化方法名，在依赖注入与 <c>[PostConstruct]</c> 之后调用。</summary>
    public string? InitMethod { get; set; }

    /// <summary>销毁方法名，在 <c>[PreDestroy]</c> 之后调用。</summary>
    public string? DestroyMethod { get; set; }
}

/// <summary>
/// 服务层组件。<see cref="ComponentAttribute"/> 的可读性别名。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ServiceAttribute : ComponentAttribute
{
    /// <summary>创建实例。</summary>
    public ServiceAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public ServiceAttribute(string name)
        : base(name)
    {
    }
}

/// <summary>
/// 持久层组件。<see cref="ComponentAttribute"/> 的可读性别名。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RepositoryAttribute : ComponentAttribute
{
    /// <summary>创建实例。</summary>
    public RepositoryAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public RepositoryAttribute(string name)
        : base(name)
    {
    }
}

/// <summary>
/// Web 层组件。<see cref="ComponentAttribute"/> 的可读性别名。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class ControllerAttribute : ComponentAttribute
{
    /// <summary>创建实例。</summary>
    public ControllerAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public ControllerAttribute(string name)
        : base(name)
    {
    }
}

/// <summary>
/// REST 风格控制器。<see cref="ControllerAttribute"/> 的别名，供 Web 集成识别。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RestControllerAttribute : ControllerAttribute
{
    /// <summary>创建实例。</summary>
    public RestControllerAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public RestControllerAttribute(string name)
        : base(name)
    {
    }
}

/// <summary>
/// 配置类：本类被注册为组件，其中标注 <see cref="BeanAttribute"/> 的方法产出的对象也会注册为 Bean。
/// </summary>
/// <remarks>
/// 与 Spring 不同，这里**不对配置类做子类增强**：在配置类内部直接调用自身的 <c>@Bean</c> 方法
/// 会得到新实例而不是容器单例。该写法由启动诊断与后续分析器提示。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ConfigurationAttribute : ComponentAttribute
{
    /// <summary>创建实例。</summary>
    public ConfigurationAttribute()
    {
    }

    /// <summary>以指定名称创建实例。</summary>
    /// <param name="name">Bean 名称。</param>
    public ConfigurationAttribute(string name)
        : base(name)
    {
    }
}
