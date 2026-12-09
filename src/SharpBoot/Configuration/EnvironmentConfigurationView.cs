using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Configuration;

/// <summary>
/// 把环境变量作为一层配置源接进来，实现 <c>[Value]</c> 的三种环境变量模式。
/// </summary>
/// <remarks>
/// <para>
/// 环境变量名与配置键的映射有两种写法，都支持：
/// </para>
/// <list type="bullet">
/// <item>原名直查，例如 <c>app.name</c> 直接查 <c>app.name</c>；</item>
/// <item>标准转换，例如 <c>app.name</c> 查 <c>APP_NAME</c>（点号与冒号转下划线、转大写）。
/// 这与 .NET 的环境变量配置提供者一致。</item>
/// </list>
/// <para>
/// 三种模式通过 <see cref="Wrap"/> 体现：
/// </para>
/// <list type="bullet">
/// <item><c>Never</c>：不包装，配置视图原样使用；</item>
/// <item><c>Fallback</c>：环境变量作为优先级最低的一层（配置源读不到时回退）；</item>
/// <item><c>Override</c>：环境变量作为优先级最高的一层（覆盖配置源）。</item>
/// </list>
/// </remarks>
public sealed class EnvironmentConfigurationView : IConfigurationView
{
    private readonly Func<string, string?> _lookup;

    /// <summary>用默认的环境变量读取方式创建实例。</summary>
    public EnvironmentConfigurationView()
        : this(Environment.GetEnvironmentVariable)
    {
    }

    /// <summary>用自定义读取方式创建实例，便于测试。</summary>
    /// <param name="lookup">按键读取值的委托。</param>
    public EnvironmentConfigurationView(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        _lookup = lookup;
    }

    /// <inheritdoc />
    public string? GetValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        // 先按原名查（支持用户显式声明 app.name 这样的变量名），再按标准转换查。
        var direct = _lookup(key);
        if (direct is not null)
        {
            return direct;
        }

        var normalized = Normalize(key);
        return normalized == key ? null : _lookup(normalized);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 环境变量是扁平结构，没有分组概念，因此不返回子节点。
    /// 需要按前缀读取时请显式枚举变量名。
    /// </remarks>
    public IReadOnlyList<string> GetChildKeys(string key) => [];

    /// <summary>
    /// 按指定模式把环境变量层叠加到配置视图上。
    /// </summary>
    /// <param name="view">基础配置视图，可为 <see langword="null"/>（表示只有环境变量）。</param>
    /// <param name="mode">模式。</param>
    /// <param name="environment">环境变量层；为 <see langword="null"/> 时用默认实现。</param>
    /// <returns>叠加后的视图。</returns>
    public static IConfigurationView Wrap(
        IConfigurationView? view,
        EnvironmentVariableMode mode,
        EnvironmentConfigurationView? environment = null)
    {
        if (mode == EnvironmentVariableMode.Never)
        {
            return view ?? InMemoryConfigurationView.Empty;
        }

        var env = environment ?? new EnvironmentConfigurationView();

        if (view is null)
        {
            return env;
        }

        // Fallback：环境变量优先级最低；Override：优先级最高。
        return mode == EnvironmentVariableMode.Fallback
            ? new CompositeConfigurationView([
                new ConfigurationSourceEntry("environment", int.MinValue, env),
                new ConfigurationSourceEntry("config", 0, view),
            ])
            : new CompositeConfigurationView([
                new ConfigurationSourceEntry("config", 0, view),
                new ConfigurationSourceEntry("environment", int.MaxValue, env),
            ]);
    }

    /// <summary>
    /// 把配置键转换为标准环境变量名：<c>app.name</c> → <c>APP_NAME</c>。
    /// </summary>
    /// <param name="key">配置键。</param>
    /// <returns>环境变量名。</returns>
    public static string Normalize(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var builder = new System.Text.StringBuilder(key.Length);
        foreach (var ch in key)
        {
            builder.Append(ch switch
            {
                '.' or ':' or '-' => '_',
                _ => char.ToUpperInvariant(ch),
            });
        }

        return builder.ToString();
    }
}
