using System.Text;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Expressions;

namespace SharpBoot.Configuration;

/// <summary>
/// 基于 <see cref="IConfigurationView"/> 的配置值解析器，实现 <c>${key}</c> 与 <c>${key:default}</c>。
/// </summary>
/// <remarks>
/// <para>
/// 当前实现覆盖占位符与类型转换；表达式（<c>#{}</c>）、<c>[PropertySource]</c> 多源叠加、
/// <c>ConfigurationProperties</c> 绑定与 <c>EnvironmentVariableMode</c> 由 sharpboot-272972.7 补齐。
/// </para>
/// <para>
/// 解析顺序（docs/decisions.md §6.4）：递归替换 <c>${}</c> → 按目标类型转换。
/// 整串只含一个占位符时返回强类型值，与文本混排时按字符串拼接。
/// </para>
/// </remarks>
public sealed class PlaceholderPropertyResolver : IConfigurationValueResolver
{
    private readonly IConfigurationView _configuration;
    private readonly IConfigurationView _withFallback;
    private readonly IConfigurationView _withOverride;
    private readonly IReadOnlyList<string> _activeProfiles;
    private readonly IExpressionEngine? _expressions;
    private readonly IContainer? _container;
    private ExpressionTemplateEvaluator? _template;

    /// <summary>创建实例。</summary>
    /// <param name="configuration">配置视图。</param>
    /// <param name="activeProfiles">已激活的 profile，用于 <c>${spring.profiles.active}</c> 之类的键。</param>
    /// <param name="environment">
    /// 环境变量层；为 <see langword="null"/> 时使用真实环境变量。
    /// 三种模式（Never/Fallback/Override）按 <c>[Value]</c> 上的声明各取所需。
    /// </param>
    /// <param name="expressions">
    /// 表达式引擎；为 <see langword="null"/> 时不支持 <c>#{}</c>，遇到会抛出明确错误。
    /// </param>
    /// <param name="container">容器；供 <c>@bean</c> 取 Bean。</param>
    public PlaceholderPropertyResolver(
        IConfigurationView configuration,
        IReadOnlyList<string>? activeProfiles = null,
        EnvironmentConfigurationView? environment = null,
        IExpressionEngine? expressions = null,
        IContainer? container = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
        _activeProfiles = activeProfiles ?? [];
        _expressions = expressions;
        _container = container;

        var env = environment ?? new EnvironmentConfigurationView();
        _withFallback = EnvironmentConfigurationView.Wrap(configuration, EnvironmentVariableMode.Fallback, env);
        _withOverride = EnvironmentConfigurationView.Wrap(configuration, EnvironmentVariableMode.Override, env);
    }

    /// <summary>占位符前缀。</summary>
    public const string PlaceholderPrefix = "${";

    /// <summary>占位符后缀。</summary>
    public const string PlaceholderSuffix = "}";

    /// <summary>使用的配置视图。</summary>
    public IConfigurationView Configuration => _configuration;

    /// <summary>
    /// 解析配置文本；整串只有一个占位符且目标类型无法由文本构造时，按配置节绑定。
    /// </summary>
    /// <param name="text">配置文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <returns>解析结果。</returns>
    /// <exception cref="InjectionException">无法解析或绑定失败。</exception>
    /// <remarks>
    /// 复杂对象（<c>Endpoint</c>、<c>List&lt;Endpoint&gt;</c>、<c>Dictionary&lt;string,T&gt;</c>）
    /// 没有「字符串 → 类型」的转换器，只能按配置节绑定，见 <see cref="TryBindSection"/>。
    /// </remarks>
    public object? Resolve(string text, Type targetType, string memberDescription)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(targetType);

        if (TryBindSection(text, _configuration, targetType, out var bound, out var bindError))
        {
            return bindError is null
                ? bound
                : throw new InjectionException(
                    $"{memberDescription} 无法把配置节绑定到 {targetType.Name}：{bindError}");
        }

        var resolved = ResolveText(text, memberDescription, []);
        if (resolved is null)
        {
            throw new InjectionException(
                $"{memberDescription} 无法解析配置 '{text}'：配置源中不存在对应键。");
        }

        return ApplyExpressionAndConvert(resolved, targetType, memberDescription, text);
    }

    /// <summary>
    /// 替换完占位符后的收尾：先求值 <c>#{}</c>，再按目标类型转换。
    /// </summary>
    /// <param name="resolved">已替换占位符的文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="original">原始配置文本。</param>
    /// <returns>转换后的值。</returns>
    /// <remarks>
    /// 两个公开重载共用这段逻辑，避免「一个支持表达式、另一个不支持」的隐蔽差异。
    /// </remarks>
    private object? ApplyExpressionAndConvert(
        string resolved,
        Type targetType,
        string memberDescription,
        string original)
    {
        // 顺序不能反：.${cond} 是集合运算符，必须先吃掉配置占位符。
        if (!ExpressionTemplate.ContainsExpression(resolved))
        {
            return ConfigurationValueConverter.Convert(resolved, targetType, memberDescription, original);
        }

        var template = EvaluateTemplate(resolved, memberDescription);

        if (template.IsSingleExpression)
        {
            if (template.Value is null)
            {
                return null;
            }

            // 单一表达式保留原始类型：直接按目标类型转换它的文本表示，
            // 不经字符串拼接，避免 double 之类的格式化差异。
            return template.Value.GetType() == targetType
                ? template.Value
                : ConfigurationValueConverter.Convert(
                    Convert.ToString(template.Value, System.Globalization.CultureInfo.InvariantCulture)
                        ?? string.Empty,
                    targetType,
                    memberDescription,
                    original);
        }

        return ConfigurationValueConverter.Convert(
            Convert.ToString(template.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            targetType,
            memberDescription,
            original);
    }

    /// <inheritdoc />
    public bool TryResolve(string text, Type targetType, out object? value)
    {
        try
        {
            value = Resolve(text, targetType, "表达式");
            return true;
        }
        catch (Exception ex) when (ex is InjectionException or FormatException or NotSupportedException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// 带环境变量模式解析配置文本。
    /// </summary>
    /// <param name="text">配置文本。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="mode">环境变量模式。</param>
    /// <param name="defaultValue">解析失败时使用的缺省值；为 <see langword="null"/> 表示无缺省值。</param>
    /// <param name="ignoreUnresolvable">解析失败时是否静默返回 <see langword="null"/>。</param>
    /// <returns>解析结果。</returns>
    /// <exception cref="InjectionException">无法解析且未声明忽略。</exception>
    /// <remarks>
    /// 这是 <c>[Value]</c> 注入的实际入口：缺省值优先级为「配置值 &gt; 环境变量（按模式） &gt; DefaultValue &gt; 抛异常或 null」。
    /// </remarks>
    public object? Resolve(
        string text,
        Type targetType,
        string memberDescription,
        EnvironmentVariableMode mode,
        object? defaultValue = null,
        bool ignoreUnresolvable = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(targetType);

        var view = mode switch
        {
            EnvironmentVariableMode.Never => _configuration,
            EnvironmentVariableMode.Override => _withOverride,
            _ => _withFallback,
        };

        if (TryBindSection(text, view, targetType, out var bound, out var bindError))
        {
            if (bindError is null)
            {
                return bound;
            }

            // 绑定失败与「键不存在」同属解析失败：让 DefaultValue / IgnoreUnresolvablePlaceholders 继续生效。
            if (defaultValue is not null)
            {
                return ConvertDefault(defaultValue, targetType, memberDescription);
            }

            if (!ignoreUnresolvable)
            {
                throw new InjectionException(
                    $"{memberDescription} 无法把配置节绑定到 {targetType.Name}：{bindError}"
                    + "请检查配置键，或设置 [Value] 的 DefaultValue / IgnoreUnresolvablePlaceholders。");
            }

            return null;
        }

        var resolved = ResolveText(text, view, memberDescription, []);
        if (resolved is null)
        {
            if (defaultValue is not null)
            {
                return ConvertDefault(defaultValue, targetType, memberDescription);
            }

            if (!ignoreUnresolvable)
            {
                throw new InjectionException(
                    $"{memberDescription} 无法解析配置 '{text}'：配置源与环境中都不存在对应键。"
                    + "请在 [Value] 上设置 DefaultValue，或添加 IgnoreUnresolvablePlaceholders = true。");
            }

            return null;
        }

        return ApplyExpressionAndConvert(resolved, targetType, memberDescription, text);
    }

    /// <summary>把 <c>[Value]</c> 的缺省值调整到目标类型。</summary>
    /// <param name="defaultValue">声明的缺省值。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <returns>可直接注入的值。</returns>
    /// <remarks>目标类型是复杂对象且缺省值已经匹配时直接返回，不尝试文本转换。</remarks>
    private static object? ConvertDefault(object defaultValue, Type targetType, string memberDescription)
        => defaultValue is IConvertible || targetType.IsInstanceOfType(defaultValue)
            ? defaultValue
            : ConfigurationValueConverter.Convert(
                Convert.ToString(defaultValue, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                targetType,
                memberDescription);

    /// <summary>
    /// 若「整串只有一个占位符」且目标类型需要按配置节绑定，则执行绑定。
    /// </summary>
    /// <param name="text">配置文本。</param>
    /// <param name="view">用于读取的配置视图。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="value">绑定结果；失败时为 <see langword="null"/>。</param>
    /// <param name="error">失败原因；成功时为 <see langword="null"/>。</param>
    /// <returns>已走配置节绑定路径返回 <see langword="true"/>；应回退到文本转换返回 <see langword="false"/>。</returns>
    /// <remarks>
    /// <para>
    /// 判定顺序（尽量保持既有行为不变）：
    /// </para>
    /// <list type="number">
    /// <item>不是单占位符，或目标类型不可绑定 → 不处理。</item>
    /// <item>占位符指向的键是叶子值且目标类型能由文本构造 → 不处理（走原有的逗号/标量转换）。</item>
    /// <item>其余情况（分组节点、或目标类型无字符串转换器）→ 按配置节绑定。</item>
    /// </list>
    /// </remarks>
    private static bool TryBindSection(
        string text,
        IConfigurationView view,
        Type targetType,
        out object? value,
        out string? error)
    {
        value = null;
        error = null;

        if (!TryGetSinglePlaceholder(text, out var key) || !ConfigurationBinder.CanBind(targetType))
        {
            return false;
        }

        var leaf = view.GetValue(key);
        if (leaf is not null && ConfigurationValueConverter.CanConvertFromString(targetType))
        {
            return false;
        }

        var result = ConfigurationBinder.Bind(view, key, targetType);
        if (!result.Succeeded)
        {
            error = result.Error ?? "绑定结果为空";
            return true;
        }

        value = result.Value;
        return true;
    }

    /// <summary>
    /// 判断文本是否恰好是一个 <c>${key}</c> 占位符（可带缺省值），并取出键。
    /// </summary>
    /// <param name="text">配置文本。</param>
    /// <param name="key">键名。</param>
    /// <returns>是单个占位符返回 <see langword="true"/>。</returns>
    private static bool TryGetSinglePlaceholder(string text, out string key)
    {
        key = string.Empty;

        if (!text.StartsWith(PlaceholderPrefix, StringComparison.Ordinal)
            || !text.EndsWith(PlaceholderSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var inner = text[PlaceholderPrefix.Length..^PlaceholderSuffix.Length];

        // 含嵌套占位符或内部还有右花括号时，不是「单一占位符」。
        if (inner.Contains(PlaceholderPrefix, StringComparison.Ordinal)
            || inner.Contains(PlaceholderSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var separator = inner.IndexOf(':', StringComparison.Ordinal);
        key = separator < 0 ? inner : inner[..separator];
        return key.Length > 0;
    }

    /// <summary>
    /// 求值模板里的 <c>#{}</c> 片段。
    /// </summary>
    /// <param name="text">已替换占位符的文本。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <returns>模板结果。</returns>
    private TemplateResult EvaluateTemplate(string text, string memberDescription)
    {
        if (_expressions is null)
        {
            throw new InjectionException(
                $"{memberDescription} 的配置 '{text}' 含表达式，但未配置 IExpressionEngine。"
                + "请在构造 PlaceholderPropertyResolver 时传入表达式引擎。");
        }

        _template ??= new ExpressionTemplateEvaluator(_expressions);

        try
        {
            return _template.Evaluate(
                text,
                new ExpressionContext(root: null, container: _container));
        }
        catch (ExpressionException ex)
        {
            throw new InjectionException(
                $"{memberDescription} 的配置 '{text}' 表达式求值失败：{ex.Message}", ex);
        }
    }

    /// <summary>
    /// 递归替换文本中的所有占位符。
    /// </summary>
    /// <param name="text">原始文本。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="visited">已访问的键，用于循环检测。</param>
    /// <returns>替换后的文本；存在无法解析的占位符时返回 <see langword="null"/>。</returns>
    internal string? ResolveText(string text, string memberDescription, HashSet<string> visited)
        => ResolveText(text, _configuration, memberDescription, visited);

    private string? ResolveText(
        string text,
        IConfigurationView view,
        string memberDescription,
        HashSet<string> visited)
    {
        var cursor = 0;
        var builder = new StringBuilder(text.Length);
        var replacedAny = false;

        while (true)
        {
            var start = text.IndexOf(PlaceholderPrefix, cursor, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, cursor, text.Length - cursor);
                break;
            }

            builder.Append(text, cursor, start - cursor);
            var end = text.IndexOf(PlaceholderSuffix, start + PlaceholderPrefix.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new InjectionException(
                    $"{memberDescription} 的配置 '{text}' 中占位符未闭合：缺少 '{PlaceholderSuffix}'。");
            }

            var inner = text[(start + PlaceholderPrefix.Length)..end];
            var (key, fallback) = SplitKeyAndDefault(inner);
            var value = Lookup(key, view, memberDescription, visited);

            if (value is null)
            {
                if (fallback is null)
                {
                    return null;
                }

                ThrowIfFallbackIsLikelyPath(key, fallback, view, memberDescription, text);
                builder.Append(fallback);
            }
            else
            {
                builder.Append(value);
            }

            replacedAny = true;
            cursor = end + PlaceholderSuffix.Length;
        }

        return replacedAny || builder.Length > 0 ? builder.ToString() : text;
    }

    private static (string Key, string? Fallback) SplitKeyAndDefault(string inner)
    {
        var separator = inner.IndexOf(':', StringComparison.Ordinal);
        return separator < 0
            ? (inner, null)
            : (inner[..separator], inner[(separator + 1)..]);
    }

    /// <summary>
    /// 检测「把路径写成冒号」的笔误：<c>${a:b}</c> 里的一半被当成了默认值。
    /// </summary>
    /// <param name="key">解析出的键。</param>
    /// <param name="fallback">解析出的默认值。</param>
    /// <param name="view">配置视图。</param>
    /// <param name="memberDescription">用于错误定位的成员描述。</param>
    /// <param name="text">原始配置文本。</param>
    /// <exception cref="InjectionException">默认值其实是路径的后半段。</exception>
    /// <remarks>
    /// <para>
    /// 占位符里的 <c>:</c> 是<b>默认值分隔符</b>（与 Spring 一致），不是路径分隔符。
    /// 因此 <c>${app:name}</c> 会被解析成「键 <c>app</c>，默认值 <c>name</c>」，
    /// 而 <c>app</c> 通常只是分组节点、取不到值，于是静默注入字面量 <c>"name"</c>。
    /// </para>
    /// <para>
    /// 判定条件刻意收得很窄，只有三条同时成立才报错：
    /// </para>
    /// <list type="number">
    /// <item>键取不到值；</item>
    /// <item>声明了默认值，且默认值里不含 <c>:</c>（含冒号时无法区分路径与复杂默认值）；</item>
    /// <item><c>键:默认值</c> 拼起来<b>恰好是一个真实存在的配置键</b>。</item>
    /// </list>
    /// <para>
    /// 第 3 条是关键：它提供了「用户本意就是那个路径」的直接证据，
    /// 因此不会误伤 <c>${app.name:unknown}</c> 这类合法的默认值写法。
    /// </para>
    /// </remarks>
    private static void ThrowIfFallbackIsLikelyPath(
        string key,
        string fallback,
        IConfigurationView view,
        string memberDescription,
        string text)
    {
        if (fallback.Length == 0 || fallback.Contains(':', StringComparison.Ordinal))
        {
            return;
        }

        var asPath = key + ":" + fallback;
        if (view.GetValue(asPath) is null)
        {
            return;
        }

        var dotPath = key + "." + fallback;

        throw new InjectionException(
            $"{memberDescription} 的配置 '{text}' 有歧义：键 '{key}' 取不到值，本应使用默认值 '{fallback}'；"
            + $"但 '{asPath}' 恰好是一个真实存在的配置键。"
            + $"占位符里的 ':' 是默认值分隔符（与 Spring 一致），不是路径分隔符——"
            + $"若本意是读取该键，请把路径写成 '{dotPath}'（如 '${{{dotPath}}}'）；"
            + $"若确实想用默认值，请换一个不与真实键冲突的默认值。");
    }

    private string? Lookup(
        string key,
        IConfigurationView view,
        string memberDescription,
        HashSet<string> visited)
    {
        if (!visited.Add(key))
        {
            throw new InjectionException(
                $"{memberDescription} 的配置出现循环引用：{string.Join(" -> ", visited)} -> {key}。");
        }

        var value = view.GetValue(key);
        if (value is null && key is "spring.profiles.active" or "spring:profiles:active")
        {
            value = string.Join(',', _activeProfiles);
        }

        if (value is null)
        {
            visited.Remove(key);
            return null;
        }

        var nested = value.Contains(PlaceholderPrefix, StringComparison.Ordinal)
            ? ResolveText(value, view, memberDescription, visited)
            : value;

        visited.Remove(key);
        return nested;
    }
}
