using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration.Microsoft;

/// <summary>
/// 把 <see cref="IConfiguration"/> 包装成 SharpBoot 的 <see cref="IConfigurationView"/>。
/// </summary>
/// <remarks>
/// <para>
/// 这是门面包与 <c>Microsoft.Extensions.Configuration</c> 之间唯一的桥。
/// 键路径同时接受 <c>:</c> 与 <c>.</c>：<c>${app.name}</c> 会被翻译成 <c>app:name</c>，
/// 因此 Spring 风格的占位符可以直接读 .NET 风格的配置。
/// </para>
/// <para>
/// 不做缓存：<see cref="IConfiguration"/> 本身支持 <c>ReloadOnChange</c>，
/// 缓存会吞掉热更新。
/// </para>
/// </remarks>
public sealed class MicrosoftConfigurationView : IConfigurationView
{
    private readonly IConfiguration _configuration;

    /// <summary>创建实例。</summary>
    /// <param name="configuration">配置根。</param>
    public MicrosoftConfigurationView(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    /// <summary>被包装的配置根。</summary>
    public IConfiguration Configuration => _configuration;

    /// <inheritdoc />
    public string? GetValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return _configuration[Translate(key)];
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var children = _configuration.GetSection(Translate(key)).GetChildren();
        var result = new List<string>();
        foreach (var child in children)
        {
            result.Add(child.Key);
        }

        return result;
    }

    /// <summary>
    /// 把 <c>.</c> 与 <c>__</c> 分隔的键翻译为 <see cref="IConfiguration"/> 使用的 <c>:</c>。
    /// </summary>
    /// <param name="key">原始键。</param>
    /// <returns>翻译后的键。</returns>
    private static string Translate(string key)
        => key.Replace("__", ":", StringComparison.Ordinal).Replace('.', ':');
}

/// <summary>
/// 便捷扩展：直接把 <see cref="IConfiguration"/> 当成 <see cref="IConfigurationView"/> 使用。
/// </summary>
public static class ConfigurationViewExtensions
{
    /// <summary>包装为 SharpBoot 配置视图。</summary>
    /// <param name="configuration">配置根。</param>
    /// <returns>配置视图。</returns>
    public static IConfigurationView AsSharpBootView(this IConfiguration configuration)
        => new MicrosoftConfigurationView(configuration);
}
