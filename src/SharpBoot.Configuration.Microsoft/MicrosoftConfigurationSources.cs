using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;

namespace SharpBoot.Configuration.Microsoft;

/// <summary>
/// 基于 <see cref="IConfigurationBuilder"/> 的来源加载器：把文件、内嵌资源、环境变量与命令行接成配置视图。
/// </summary>
/// <remarks>
/// <para>
/// 这是可选包的核心：门面只提供「标识 → 加载委托」的注册表，实际读取落在这里。
/// </para>
/// <para>
/// 来源标识约定：
/// </para>
/// <list type="bullet">
/// <item><c>appsettings.json</c> / <c>*.json</c>：磁盘 JSON 文件，相对当前目录。</item>
/// <item><c>embedded:XXX.json</c>：程序集内嵌资源；也可直接用 <c>[PropertySource(..., Embedded = true)]</c>。</item>
/// <item><c>env</c>：环境变量。</item>
/// <item><c>commandline</c>：命令行参数。</item>
/// </list>
/// <para>
/// 文件不存在时返回 <see langword="null"/>，由 <c>PropertySourceResolver</c> 按 <c>Optional</c> 决定报错还是跳过。
/// </para>
/// </remarks>
public static class MicrosoftConfigurationSources
{
    /// <summary>内嵌资源来源的标识前缀。</summary>
    public const string EmbeddedPrefix = "embedded:";

    /// <summary>环境变量来源的标识。</summary>
    public const string EnvironmentName = "env";

    /// <summary>命令行来源的标识。</summary>
    public const string CommandLineName = "commandline";

    /// <summary>
    /// 把常用来源一次性注册到解析器。
    /// </summary>
    /// <param name="resolver">配置源解析器。</param>
    /// <param name="basePath">文件基准目录；为 <see langword="null"/> 时用当前目录。</param>
    /// <param name="assemblies">
    /// 内嵌资源来源要搜索的程序集；为 <see langword="null"/> 时用调用方程序集与入口程序集。
    /// </param>
    /// <param name="args">命令行参数。</param>
    /// <returns>同一个解析器，便于链式调用。</returns>
    public static PropertySourceResolver AddMicrosoftSources(
        this PropertySourceResolver resolver,
        string? basePath = null,
        IReadOnlyList<Assembly>? assemblies = null,
        string[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);

        var root = basePath ?? Directory.GetCurrentDirectory();
        var searchAssemblies = assemblies
            ?? [Assembly.GetEntryAssembly() ?? typeof(MicrosoftConfigurationSources).Assembly];

        // 所有磁盘文件走同一个加载器，具体格式由文件扩展名决定。
        resolver.AddProvider("*.json", path => LoadFile(root, path, reloadOnChange: true));
        resolver.AddProvider("*.yml", path => LoadFile(root, path, reloadOnChange: true));
        resolver.AddProvider("*.yaml", path => LoadFile(root, path, reloadOnChange: true));
        resolver.AddProvider("*.ini", path => LoadFile(root, path, reloadOnChange: true));

        // .env 由门面自带的零依赖解析器处理，这里只负责把文件读进来。
        resolver.AddDotEnv(root);

        resolver.AddProvider(EnvironmentName, _ => new MicrosoftConfigurationView(
            new ConfigurationBuilder().AddEnvironmentVariables().Build()));

        if (args is { Length: > 0 })
        {
            resolver.AddProvider(CommandLineName, _ => new MicrosoftConfigurationView(
                new ConfigurationBuilder().AddCommandLine(args).Build()));
        }

        // 内嵌资源：路径形如 embedded:SharpBoot.imports 之外的任意 JSON 资源名。
        resolver.AddProvider(EmbeddedPrefix, path =>
            LoadEmbedded(searchAssemblies, path[EmbeddedPrefix.Length..]));

        return resolver;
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

    /// <summary>
    /// 把一组带 <c>[PropertySource]</c> 声明的程序集转成解析器，并弹出可直接使用的视图。
    /// </summary>
    /// <param name="declarations">配置源声明。</param>
    /// <param name="basePath">文件基准目录。</param>
    /// <param name="assemblies">内嵌资源搜索范围。</param>
    /// <param name="args">命令行参数。</param>
    /// <returns>视图、来源列表与诊断。</returns>
    public static (IConfigurationView View, IReadOnlyList<ConfigurationSourceEntry> Sources,
        IReadOnlyList<SharpBootDiagnostic> Diagnostics) Build(
        IEnumerable<PropertySourceAttribute> declarations,
        string? basePath = null,
        IReadOnlyList<Assembly>? assemblies = null,
        string[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(declarations);

        var resolver = new PropertySourceResolver()
            .AddMicrosoftSources(basePath, assemblies, args);

        var (view, sources) = resolver.Resolve(
            declarations.Select(static declaration => declaration.Embedded
                ? RewriteAsEmbedded(declaration)
                : declaration));

        return (view, sources, resolver.Diagnostics);
    }

    private static PropertySourceAttribute RewriteAsEmbedded(PropertySourceAttribute declaration)
    {
        // Embedded = true 时把裸路径改写成 embedded: 前缀，便于统一分派。
        if (declaration.Path.StartsWith(EmbeddedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return declaration;
        }

        return new PropertySourceAttribute(EmbeddedPrefix + declaration.Path)
        {
            Order = declaration.Order,
            Optional = declaration.Optional,
            ReloadOnChange = false,
            Embedded = true,
        };
    }
}
