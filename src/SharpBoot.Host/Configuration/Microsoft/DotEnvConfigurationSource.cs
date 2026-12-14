using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using SharpBoot.Configuration;

namespace SharpBoot.Configuration.Microsoft;

/// <summary>
/// 把 <c>.env</c> 文件接入 <see cref="IConfigurationBuilder"/>。
/// </summary>
/// <remarks>
/// <para>
/// Host 包只承接 <see cref="IConfiguration"/> 这一件事：JSON、环境变量、命令行等配置源
/// 由调用方自己用 <c>Microsoft.Extensions.Configuration</c> 构建。
/// <c>.env</c> 是门面自带的零依赖解析器（<see cref="DotEnvConfigurationView"/>），
/// 这里额外把它做成一个标准配置源，方便与其它来源在同一个构建器里叠加。
/// </para>
/// <para>
/// 键的层级规则：<c>_</c>、<c>.</c> 与 <c>__</c> 都视为层级分隔符，
/// <c>APP_NAME=booking</c> 等价于 <c>app:name</c>，因此既可以用
/// <c>configuration["app:name"]</c> 读取，也能通过 <c>[Value("${app.name}")]</c> 命中。
/// </para>
/// </remarks>
public static class DotEnvConfigurationBuilderExtensions
{
    /// <summary>把 <c>.env</c> 文件加入配置构建器。</summary>
    /// <param name="builder">配置构建器。</param>
    /// <param name="path">
    /// 文件路径。相对路径按当前工作目录解析；与 <c>appsettings.json</c> 并列时
    /// 可传 <c>Path.Combine(AppContext.BaseDirectory, ".env")</c>。
    /// </param>
    /// <param name="optional">文件不存在时是否忽略，默认 <see langword="true"/>。</param>
    /// <returns>同一个构建器，便于链式调用。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> 或 <paramref name="path"/> 为 <see langword="null"/>。</exception>
    public static IConfigurationBuilder AddDotEnv(
        this IConfigurationBuilder builder,
        string path,
        bool optional = true)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(path);

        return builder.Add(new DotEnvConfigurationSource(path, optional));
    }
}

/// <summary>
/// <c>.env</c> 配置源：每次构建出一个独立的 <see cref="DotEnvConfigurationProvider"/>。
/// </summary>
internal sealed class DotEnvConfigurationSource : IConfigurationSource
{
    private readonly string _path;
    private readonly bool _optional;

    internal DotEnvConfigurationSource(string path, bool optional)
    {
        _path = path;
        _optional = optional;
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder)
        => new DotEnvConfigurationProvider(_path, _optional);
}

/// <summary>
/// 把 <see cref="DotEnvConfigurationView"/> 适配成 <see cref="IConfigurationProvider"/>。
/// </summary>
/// <remarks>
/// <para>
/// <b>读取</b>直接委托给 <see cref="DotEnvConfigurationView.GetValue"/>：
/// 它自带「原名 → 标准转换 → 宽松匹配」三级查找，因此无论调用方用
/// <c>app:name</c>、<c>app.name</c> 还是 <c>APP_NAME</c> 都能命中。
/// </para>
/// <para>
/// <b>子节点枚举</b>需要预先建立层级索引：把原始键的 <c>_</c>、<c>__</c>、<c>.</c>
/// 统一折叠成 <c>:</c> 并转小写，因此 <c>GET app</c> 的子节点是 <c>name</c>。
/// </para>
/// <para>
/// 不支持热更新：<see cref="GetReloadToken"/> 返回永远不变的令牌，与
/// <see cref="DotEnvConfigurationView.Load"/> 一次读入的行为一致。
/// </para>
/// </remarks>
internal sealed class DotEnvConfigurationProvider : IConfigurationProvider
{
    private readonly string _path;
    private readonly bool _optional;
    private readonly Dictionary<string, string?> _overrides = new(StringComparer.OrdinalIgnoreCase);

    private DotEnvConfigurationView _view = DotEnvConfigurationView.Empty;
    private List<string> _hierarchicalKeys = [];

    internal DotEnvConfigurationProvider(string path, bool optional)
    {
        _path = path;
        _optional = optional;
    }

    /// <inheritdoc />
    public bool TryGet(string key, out string? value)
    {
        if (_overrides.TryGetValue(key, out value))
        {
            return value is not null;
        }

        value = _view.GetValue(key);
        return value is not null;
    }

    /// <inheritdoc />
    /// <remarks>只影响当前 provider 实例，不会回写文件。</remarks>
    public void Set(string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        _overrides[key] = value;
    }

    /// <inheritdoc />
    public IChangeToken GetReloadToken() => NeverChangeToken.Instance;

    /// <inheritdoc />
    /// <exception cref="FileNotFoundException">
    /// 文件不存在且创建源时 <c>optional</c> 为 <see langword="false"/>。
    /// </exception>
    public void Load()
    {
        var view = DotEnvConfigurationView.Load(_path);
        if (view is null)
        {
            if (!_optional)
            {
                throw new FileNotFoundException($".env 文件不存在：{_path}", _path);
            }

            _view = DotEnvConfigurationView.Empty;
            _hierarchicalKeys = [];
            return;
        }

        _view = view;
        _hierarchicalKeys = [.. view.Entries.Keys.Select(ToHierarchicalKey)];
    }

    /// <inheritdoc />
    public IEnumerable<string> GetChildKeys(IEnumerable<string> earlierKeys, string? parentPath)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string key)
        {
            if (key.Length > 0 && seen.Add(key))
            {
                result.Add(key);
            }
        }

        // 契约要求把前述 provider 已返回的键并进来，否则上层会丢兄弟节点。
        if (earlierKeys is not null)
        {
            foreach (var key in earlierKeys)
            {
                Add(key);
            }
        }

        var prefix = string.IsNullOrEmpty(parentPath)
            ? string.Empty
            : ConfigurationKey.NormalizePath(parentPath) + ":";

        foreach (var key in _hierarchicalKeys)
        {
            AddChildOf(key, prefix, Add);
        }

        foreach (var key in _overrides.Keys)
        {
            AddChildOf(ToHierarchicalKey(key), prefix, Add);
        }

        result.Sort(static (left, right) => string.CompareOrdinal(left, right));
        return result;
    }

    /// <summary>
    /// 把 dotenv 键折叠成 <see cref="IConfiguration"/> 风格的层级键：
    /// <c>APP_NAME</c> → <c>app:name</c>，<c>app.retry-count</c> → <c>app:retry-count</c>。
    /// </summary>
    /// <param name="dotEnvKey">原始键。</param>
    /// <returns>以 <c>:</c> 分层的键。</returns>
    private static string ToHierarchicalKey(string dotEnvKey)
        => ConfigurationKey.NormalizePath(dotEnvKey).Replace('_', ':').ToLowerInvariant();

    /// <summary>取 <paramref name="key"/> 在 <paramref name="prefix"/> 之下的直接子段。</summary>
    /// <param name="key">层级键。</param>
    /// <param name="prefix">父路径（以 <c>:</c> 结尾，根节点为空串）。</param>
    /// <param name="add">收集回调。</param>
    private static void AddChildOf(string key, string prefix, Action<string> add)
    {
        if (prefix.Length == 0)
        {
            var separator = key.IndexOf(':');
            add(separator < 0 ? key : key[..separator]);
            return;
        }

        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var rest = key[prefix.Length..];
        var next = rest.IndexOf(':');
        add(next < 0 ? rest : rest[..next]);
    }

    /// <summary>永远不变的变更令牌：dotenv 一次读入，不跟踪文件变化。</summary>
    private sealed class NeverChangeToken : IChangeToken
    {
        internal static readonly NeverChangeToken Instance = new();

        public bool HasChanged => false;

        public bool ActiveChangeCallbacks => false;

        public IDisposable RegisterChangeCallback(Action<object?> callback, object? state)
            => NullDisposable.Instance;

        private sealed class NullDisposable : IDisposable
        {
            internal static readonly NullDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
