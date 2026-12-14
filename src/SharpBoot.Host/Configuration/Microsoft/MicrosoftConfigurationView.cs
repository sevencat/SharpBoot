using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration.Microsoft;

/// <summary>
/// 把 <see cref="IConfiguration"/> 包装成 SharpBoot 的 <see cref="IConfigurationView"/>。
/// </summary>
/// <remarks>
/// <para>
/// 这是门面包与 <c>Microsoft.Extensions.Configuration</c> 之间唯一的桥。
/// 键路径同时接受 <c>:</c>、<c>.</c> 与 <c>__</c>：<c>${app.name}</c> 会被翻译成 <c>app:name</c>，
/// 因此 Spring 风格的占位符可以直接读 .NET 风格的配置。
/// </para>
/// <para>
/// 还会忽略连字符与下划线的差异（<c>retry-count</c> ≡ <c>retryCount</c>），
/// 精确写法优先。对齐 Spring 的 relaxed binding。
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

        var translated = Translate(key);
        var exact = _configuration[translated];
        if (exact is not null)
        {
            return exact;
        }

        // 宽松兜底：逐段找真实存在的节点（IConfiguration 本身只忽略大小写）。
        return ResolveSectionLoose(translated)?.Value;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetChildKeys(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var translated = Translate(key);
        var children = _configuration.GetSection(translated).GetChildren().ToList();
        if (children.Count > 0 || translated.Length == 0)
        {
            return [.. children.Select(static child => child.Key)];
        }

        var resolved = ResolveSectionLoose(translated);
        return resolved is null ? [] : [.. resolved.GetChildren().Select(static child => child.Key)];
    }

    /// <summary>
    /// 把 <c>.</c> 与 <c>__</c> 分隔的键翻译为 <see cref="IConfiguration"/> 使用的 <c>:</c>。
    /// </summary>
    /// <param name="key">原始键。</param>
    /// <returns>翻译后的键。</returns>
    private static string Translate(string key) => ConfigurationKey.NormalizePath(key);

    /// <summary>
    /// 逐段宽松解析：每层都接受大小写与 <c>-</c>/<c>_</c> 的差异。
    /// </summary>
    /// <param name="path">已翻译为 <c>:</c> 分层的路径。</param>
    /// <returns>匹配到的配置节；任一层找不到时返回 <see langword="null"/>。</returns>
    private IConfigurationSection? ResolveSectionLoose(string path)
    {
        IConfiguration current = _configuration;

        foreach (var segment in path.Split(ConfigurationKey.PathSeparator))
        {
            var next = current.GetChildren()
                .FirstOrDefault(child => ConfigurationKey.LooselyEquals(child.Key, segment));

            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current as IConfigurationSection;
    }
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
