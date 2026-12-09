using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;

namespace SharpBoot.Configuration;

/// <summary>
/// 解析 <c>[PropertySource]</c> 声明并组装配置视图。
/// </summary>
/// <remarks>
/// <para>
/// 门面包不读文件：它只认识「注册进来源表的 <see cref="IConfigurationView"/>」。
/// 文件与内嵌资源的读取由可选的适配包提供，通过 <see cref="AddProvider"/> 注册进来。
/// 这样门面保持零依赖，同时第三方配置系统也能作为来源接入。
/// </para>
/// <para>
/// 来源的典型叠加顺序（值小者先，后者覆盖）：
/// </para>
/// <code>
/// 默认源（appsettings.json）  order 0
/// 内部资源（jar 内配置）      order 0
/// 环境变量                    order int.MaxValue（Override 模式）
/// </code>
/// </remarks>
public sealed class PropertySourceResolver
{
    private readonly Dictionary<string, Func<string, IConfigurationView?>> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<SharpBootDiagnostic> _diagnostics = [];

    /// <summary>
    /// 注册一种来源的加载方式。
    /// </summary>
    /// <param name="scheme">
    /// 来源标识，与 <c>[PropertySource]</c> 的 <see cref="PropertySourceAttribute.Path"/> 对应；
    /// 用 <c>*</c> 表示默认处理器（未命中其它标识时使用）。
    /// </param>
    /// <param name="factory">
    /// 加载委托：接收 <c>Path</c>，返回配置视图；返回 <see langword="null"/> 表示来源不可用（例如文件不存在）。
    /// </param>
    public void AddProvider(string scheme, Func<string, IConfigurationView?> factory)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        ArgumentNullException.ThrowIfNull(factory);

        _providers[scheme] = factory;
    }

    /// <summary>已注册的来源标识。</summary>
    public IReadOnlyCollection<string> Schemes => _providers.Keys;

    /// <summary>解析期产生的诊断。</summary>
    public IReadOnlyList<SharpBootDiagnostic> Diagnostics => _diagnostics;

    /// <summary>
    /// 根据一组 <c>[PropertySource]</c> 声明组装叠加视图。
    /// </summary>
    /// <param name="declarations">声明集合，通常来自扫描结果。</param>
    /// <param name="fallback">没有任何来源可用时的兜底视图。</param>
    /// <returns>叠加视图与来源列表。</returns>
    public (IConfigurationView View, IReadOnlyList<ConfigurationSourceEntry> Sources) Resolve(
        IEnumerable<PropertySourceAttribute> declarations,
        IConfigurationView? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(declarations);

        _diagnostics.Clear();
        var sources = new List<ConfigurationSourceEntry>();
        var index = 0;

        foreach (var declaration in declarations)
        {
            // 未显式指定顺序时按声明顺序递增，保证「后声明的覆盖先声明的」。
            var order = declaration.Order ?? index;

            var view = Load(declaration);
            if (view is null)
            {
                if (!declaration.Optional)
                {
                    _diagnostics.Add(new SharpBootDiagnostic
                    {
                        Level = SharpBootDiagnosticLevel.Error,
                        Code = DiagnosticCodes.PropertySourceUnavailable,
                        Message = $"配置源 '{declaration.Path}' 无法加载，且未声明 Optional。"
                            + $"已注册的加载方式：{string.Join(", ", _providers.Keys)}。",
                    });
                }
                else
                {
                    _diagnostics.Add(new SharpBootDiagnostic
                    {
                        Level = SharpBootDiagnosticLevel.Information,
                        Code = DiagnosticCodes.ConditionNotMatched,
                        Message = $"配置源 '{declaration.Path}' 不可用，已跳过（Optional）。",
                    });
                }

                index++;
                continue;
            }

            sources.Add(new ConfigurationSourceEntry(declaration.Path, order, view));
            index++;
        }

        if (sources.Count == 0)
        {
            return (fallback ?? InMemoryConfigurationView.Empty, sources);
        }

        // 返回的列表按实际叠加顺序排列，便于日志与排障验证「谁覆盖谁」。
        sources.Sort(static (left, right) => left.Order.CompareTo(right.Order));
        return (new CompositeConfigurationView(sources), sources);
    }

    private IConfigurationView? Load(PropertySourceAttribute declaration)
    {
        var path = declaration.Path;
        var factory = FindFactory(path);
        if (factory is null)
        {
            return null;
        }

        try
        {
            return factory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            _diagnostics.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Error,
                Code = DiagnosticCodes.PropertySourceUnavailable,
                Message = $"加载配置源 '{path}' 时出错：{ex.Message}",
            });
            return null;
        }
    }

    /// <summary>
    /// 注册 <c>.env</c> 文件的加载方式。
    /// </summary>
    /// <param name="basePath">文件基准目录；为 <see langword="null"/> 时用当前目录。</param>
    /// <returns>同一个解析器，便于链式调用。</returns>
    /// <remarks>
    /// <c>.env</c> 是纯文本格式，解析器 <see cref="DotEnvConfigurationView"/> 在门面内、零依赖，
    /// 因此这里不需要任何第三方配置库。文件不存在时返回 <see langword="null"/>，
    /// 由 <c>[PropertySource(..., Optional = true)]</c> 决定报错还是跳过。
    /// </remarks>
    public PropertySourceResolver AddDotEnv(string? basePath = null)
    {
        var root = basePath ?? Directory.GetCurrentDirectory();
        AddProvider("*.env", path => DotEnvConfigurationView.Load(
            Path.IsPathRooted(path) ? path : Path.Combine(root, path)));

        return this;
    }

    /// <summary>
    /// 按优先级查找加载方式：精确标识 → 扩展名模式（<c>*.json</c>）→ 默认处理器（<c>*</c>）。
    /// </summary>
    /// <param name="path">来源标识。</param>
    /// <returns>加载委托；没有可用处理器时返回 <see langword="null"/>。</returns>
    private Func<string, IConfigurationView?>? FindFactory(string path)
    {
        if (_providers.TryGetValue(path, out var exact))
        {
            return exact;
        }

        var extension = Path.GetExtension(path);
        if (extension.Length > 0 && _providers.TryGetValue("*" + extension, out var byExtension))
        {
            return byExtension;
        }

        return _providers.TryGetValue("*", out var fallback) ? fallback : null;
    }
}
