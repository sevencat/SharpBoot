using System.Diagnostics.CodeAnalysis;

namespace SharpBoot.Abstractions;

/// <summary>
/// 只读配置视图。框架内部与公开 API 一律使用本接口，不直接依赖任何配置库。
/// </summary>
/// <remarks>
/// <para>
/// 只定义两个成员，是为了让适配成本足够低：把 <c>Microsoft.Extensions.Configuration.IConfiguration</c>
/// 接进来只需要一个十行的适配器（见 <c>Sevencat.SharpBoot.Configuration.Microsoft</c>），
/// 把它换成别的配置系统也只实现这两个方法。
/// </para>
/// <para>
/// 键路径同时接受 <c>:</c> 与 <c>.</c> 作为分隔符，因此 <c>${app.name}</c>（Spring 习惯）
/// 与 <c>app:name</c>（.NET 习惯）指向同一个配置项。
/// </para>
/// </remarks>
public interface IConfigurationView
{
    /// <summary>
    /// 读取叶子节点的字符串值。
    /// </summary>
    /// <param name="key">键路径，例如 <c>app.name</c> 或 <c>app:name</c>。</param>
    /// <returns>值；键不存在或该键只是分组节点时返回 <see langword="null"/>。</returns>
    string? GetValue(string key);

    /// <summary>
    /// 读取指定路径下的直接子节点名。
    /// </summary>
    /// <param name="key">父路径；空字符串表示根。</param>
    /// <returns>子节点名（不含父路径）；没有子节点时为空列表。</returns>
    IReadOnlyList<string> GetChildKeys(string key);
}

/// <summary>
/// <see cref="IConfigurationView"/> 的通用扩展：把两个原始操作组合成常用判断。
/// </summary>
public static class ConfigurationViewExtensions
{
    /// <summary>
    /// 判断键是否存在。分组节点（只有子节点、没有值）也算存在。
    /// </summary>
    /// <param name="view">配置视图。</param>
    /// <param name="key">键路径。</param>
    /// <returns>存在返回 <see langword="true"/>。</returns>
    public static bool Exists(this IConfigurationView view, string key)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(key);

        return view.GetValue(key) is not null || view.GetChildKeys(key).Count > 0;
    }

    /// <summary>
    /// 读取值并转换为目标类型；键不存在时返回 <see langword="false"/>。
    /// </summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="view">配置视图。</param>
    /// <param name="key">键路径。</param>
    /// <param name="value">转换结果；返回 <see langword="false"/> 时为默认值。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    /// <remarks>转换规则与 <c>${key}</c> 占位符一致，见 docs/decisions.md §6.2。</remarks>
    public static bool TryGetValue<T>(this IConfigurationView view, string key, out T? value)
    {
        ArgumentNullException.ThrowIfNull(view);

        var raw = view.GetValue(key);
        if (raw is null)
        {
            value = default;
            return false;
        }

        try
        {
            value = (T?)SharpBoot.Configuration.ConfigurationValueConverter.Convert(raw, typeof(T), key);
            return true;
        }
        catch (Exception ex) when (ex is InjectionException or FormatException or InvalidCastException
            or OverflowException)
        {
            value = default;
            return false;
        }
    }

    /// <summary>
    /// 递归枚举指定路径下的全部叶子节点，返回「相对路径 → 值」。
    /// </summary>
    /// <param name="view">配置视图。</param>
    /// <param name="key">起始路径；空字符串表示根。</param>
    /// <returns>叶子节点集合，键为相对路径。</returns>
    /// <remarks>供强类型绑定使用：拿到扁平结果后按属性名匹配即可，无需理解配置库的层次结构。</remarks>
    public static IReadOnlyList<KeyValuePair<string, string?>> GetLeaves(this IConfigurationView view, string key)
    {
        ArgumentNullException.ThrowIfNull(view);

        var result = new List<KeyValuePair<string, string?>>();
        CollectLeaves(view, key, string.Empty, result, depth: 0);
        return result;
    }

    private static void CollectLeaves(
        IConfigurationView view,
        string path,
        string relativePrefix,
        List<KeyValuePair<string, string?>> sink,
        int depth)
    {
        // 防御畸形配置造成的无限递归。
        if (depth > 32)
        {
            return;
        }

        var value = view.GetValue(path);
        if (value is not null)
        {
            sink.Add(new KeyValuePair<string, string?>(relativePrefix, value));
        }

        foreach (var child in view.GetChildKeys(path))
        {
            var childPath = path.Length == 0 ? child : $"{path}:{child}";
            var childRelative = relativePrefix.Length == 0 ? child : $"{relativePrefix}:{child}";
            CollectLeaves(view, childPath, childRelative, sink, depth + 1);
        }
    }
}
