namespace SharpBoot.Abstractions;

/// <summary>
/// 稳定的诊断事件码。用户可按码搜索文档或过滤日志，因此这些值不能再改。
/// </summary>
public static class DiagnosticCodes
{
    /// <summary>运行时不支持动态代码，AOP 已降级为 no-op。</summary>
    public const string AopDisabled = "SB1001";

    /// <summary>目标类型没有可代理接口，切面未生效。</summary>
    public const string AspectSkippedNoInterface = "SB1002";

    /// <summary>Bean 名称重复，后者覆盖前者。</summary>
    public const string DuplicateBeanName = "SB1010";

    /// <summary>存在多个标注 <c>[Autowired]</c> 的构造器。</summary>
    public const string MultipleAutowiredConstructors = "SB1011";

    /// <summary>构造器选择不唯一。</summary>
    public const string AmbiguousConstructor = "SB1012";

    /// <summary>注入目标不可写（属性缺少 setter 或字段只读）。</summary>
    public const string InjectionTargetNotWritable = "SB1013";

    /// <summary>类型没有公开构造器，且未声明工厂方法。</summary>
    public const string NoPublicConstructor = "SB1014";

    /// <summary>组件注解与方法级注解同时出现，后者被忽略。</summary>
    public const string ConflictingInjectionAnnotation = "SB1015";

    /// <summary>生命周期方法签名非法（带参数或重复声明）。</summary>
    public const string LifecycleMethodInvalid = "SB1016";

    /// <summary>生命周期回调执行时抛出异常。</summary>
    public const string LifecycleCallbackFailed = "SB1017";

    /// <summary>声明的依赖（<c>[DependsOn]</c>）找不到对应注册。</summary>
    public const string DependsOnMissing = "SB1018";

    /// <summary>单例预实例化失败。</summary>
    public const string EagerInstantiationFailed = "SB1019";

    /// <summary>开放泛型注册在后端能力上有降级（如属性注入、AOP 不生效）。</summary>
    public const string OpenGenericNotSupported = "SB1070";

    /// <summary><c>[Import]</c> 指定的类型既不是组件也不是 <c>IImportSelector</c>。</summary>
    public const string ImportTypeIgnored = "SB1020";

    /// <summary><c>IImportSelector</c> 无法实例化。</summary>
    public const string ImportSelectorInstantiationFailed = "SB1021";

    /// <summary>条件不满足，注册被跳过。</summary>
    public const string ConditionNotMatched = "SB1030";

    /// <summary>重复的配置源声明已被合并。</summary>
    public const string DuplicatePropertySource = "SB1040";

    /// <summary>配置源无法加载（路径不存在、格式错误、没有对应的加载方式）。</summary>
    public const string PropertySourceUnavailable = "SB1041";

    /// <summary>配置绑定失败（值无法转换、前缀下无配置、存在未知键）。</summary>
    public const string ConfigurationBindingFailed = "SB1042";

    /// <summary>使用了条件表达式，但没有配置表达式引擎。</summary>
    public const string ExpressionEngineMissing = "SB1060";

    /// <summary>条件表达式求值抛异常。</summary>
    public const string ExpressionEvaluationFailed = "SB1061";

    /// <summary>自动配置类无法构建组件描述（例如没有可用的构造器）。</summary>
    public const string AutoConfigurationBuildFailed = "SB1053";

    /// <summary>自动配置清单无法解析（类型不存在、缺少注解、无法读取）。</summary>
    public const string AutoConfigurationManifestInvalid = "SB1050";

    /// <summary>自动配置之间的 <c>before</c>/<c>after</c> 出现环，已按稳定顺序回退。</summary>
    public const string AutoConfigurationCycle = "SB1051";

    /// <summary>标注 <c>[AutoConfiguration]</c> 的类被组件扫描到并已跳过。</summary>
    public const string AutoConfigurationScanned = "SB1052";
}
