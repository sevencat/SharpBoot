namespace SharpBoot.Abstractions;

/// <summary>
/// 配置值解析器：把 <c>${key}</c>、<c>#{expr}</c> 与混合模板解析为目标类型。
/// </summary>
/// <remarks>
/// 实现由引擎提供，遵循 docs/decisions.md §6 的优先级：先占位符递归替换，再表达式求值，最后类型转换。
/// </remarks>
public interface IPropertyResolver
{
    /// <summary>解析配置文本。</summary>
    /// <param name="text">注解中声明的原始文本，例如 <c>${app.name:unknown}</c>。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">出错时用于定位的成员描述，例如 <c>SampleService.Name</c>。</param>
    /// <returns>转换后的值。</returns>
    /// <exception cref="InvalidOperationException">无法解析且未声明忽略。</exception>
    object? Resolve(string text, Type targetType, string memberDescription);

    /// <summary>尝试解析配置文本，失败时不抛异常。</summary>
    /// <param name="text">注解中声明的原始文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="value">解析结果。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    bool TryResolve(string text, Type targetType, out object? value);
}

/// <summary>
/// 支持 <c>[Value]</c> 完整语义（环境变量模式、缺省值、忽略失败）的解析器。
/// </summary>
/// <remarks>
/// 单独成接口而不塞进 <see cref="IPropertyResolver"/>：只做基础占位符的实现不必关心环境变量，
/// 需要完整语义时再实现本接口，引擎会自动识别并使用。
/// </remarks>
public interface IConfigurationValueResolver : IPropertyResolver
{
    /// <summary>按 <c>[Value]</c> 声明的语义解析。</summary>
    /// <param name="text">配置文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="mode">环境变量模式。</param>
    /// <param name="defaultValue">解析失败时的缺省值。</param>
    /// <param name="ignoreUnresolvable">解析失败时是否静默返回 <see langword="null"/>。</param>
    /// <returns>解析结果。</returns>
    object? Resolve(
        string text,
        Type targetType,
        string memberDescription,
        Attributes.EnvironmentVariableMode mode,
        object? defaultValue = null,
        bool ignoreUnresolvable = false);
}
