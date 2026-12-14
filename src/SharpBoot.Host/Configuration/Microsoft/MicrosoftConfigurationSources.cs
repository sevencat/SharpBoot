using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Configuration.Microsoft;

/// <summary>
/// 基于 <see cref="IConfigurationBuilder"/> 的配置视图加载器：把文件、内嵌资源、
/// 环境变量与命令行转成 <see cref="IConfigurationView"/>。
/// </summary>
/// <remarks>
/// <para>
/// 只提供「加载成视图」的工厂方法，不维护来源注册表：叠加由
/// <see cref="CompositeConfigurationView"/> 完成，调用方直接组合即可。
/// </para>
/// <para>
/// 文件不存在时返回 <see langword="null"/>，由调用方决定报错还是跳过。
/// </para>
/// </remarks>
public static class MicrosoftConfigurationSources
{
    /// <summary>从环境变量构造视图。</summary>
    /// <returns>配置视图。</returns>
    public static IConfigurationView FromEnvironment()
        => new MicrosoftConfigurationView(
            new ConfigurationBuilder().AddEnvironmentVariables().Build());

    /// <summary>从命令行参数构造视图。</summary>
    /// <param name="args">命令行参数，形如 <c>--app:name=value</c>。</param>
    /// <returns>配置视图。</returns>
    public static IConfigurationView FromCommandLine(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        return new MicrosoftConfigurationView(
            new ConfigurationBuilder().AddCommandLine(args).Build());
    }

    /// <summary>
    /// 加载磁盘上的配置文件。
    /// </summary>
    /// <param name="basePath">基准目录。</param>
    /// <param name="path">相对路径或绝对路径。</param>
    /// <param name="reloadOnChange">是否监听变化。</param>
    /// <returns>配置视图；文件不存在时返回 <see langword="null"/>。</returns>
    public static IConfigurationView? LoadFile(string basePath, string path, bool reloadOnChange = true)
    {
        ArgumentNullException.ThrowIfNull(basePath);
        ArgumentNullException.ThrowIfNull(path);

        var fullPath = Path.IsPathRooted(path) ? path : Path.Combine(basePath, path);
        if (!File.Exists(fullPath))
        {
            return null;
        }

        var extension = Path.GetExtension(fullPath);
        var builder = new ConfigurationBuilder()
            .SetBasePath(Path.GetDirectoryName(fullPath) ?? basePath);

        switch (extension.ToLowerInvariant())
        {
            case ".json":
                builder.AddJsonFile(Path.GetFileName(fullPath), optional: true, reloadOnChange);
                break;
            case ".ini":
                // .ini 支持由 Microsoft.Extensions.Configuration.Ini 提供；本包不引它以减依赖，
                // .ini 走 YAML 之外的自定义路径时请自行注册加载器。
                return new MicrosoftConfigurationView(new ConfigurationBuilder().Build());
            default:
                // 未支持扩展名：返回空视图而不是报错，由调用方的诊断决定如何处理。
                return new MicrosoftConfigurationView(new ConfigurationBuilder().Build());
        }

        return new MicrosoftConfigurationView(builder.Build());
    }

    /// <summary>
    /// 从程序集内嵌资源加载 JSON 配置。
    /// </summary>
    /// <param name="assemblies">要搜索的程序集。</param>
    /// <param name="resourceName">资源名；匹配完整名或以 <c>.资源名</c> 结尾的名字。</param>
    /// <returns>配置视图；资源不存在时返回 <see langword="null"/>。</returns>
    public static IConfigurationView? LoadEmbedded(IReadOnlyList<Assembly> assemblies, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(resourceName);

        foreach (var assembly in assemblies)
        {
            var actual = FindResource(assembly, resourceName);
            if (actual is null)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(actual);
            if (stream is null)
            {
                continue;
            }

            var builder = new ConfigurationBuilder().AddJsonStream(stream);
            return new MicrosoftConfigurationView(builder.Build());
        }

        return null;
    }

    /// <summary>
    /// 加载内嵌资源，使用 EF 风格的文件提供者——支持 <c>ReloadOnChange</c> 之外的常规读取。
    /// </summary>
    /// <param name="assembly">资源所在程序集。</param>
    /// <param name="resourceName">资源名。</param>
    /// <returns>配置视图；资源不存在时返回 <see langword="null"/>。</returns>
    public static IConfigurationView? LoadEmbedded(Assembly assembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return LoadEmbedded([assembly], resourceName);
    }

    private static string? FindResource(Assembly assembly, string resourceName)
    {
        foreach (var candidate in assembly.GetManifestResourceNames())
        {
            if (candidate == resourceName
                || candidate.EndsWith("." + resourceName, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }
}
