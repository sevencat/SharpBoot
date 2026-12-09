namespace SharpBoot.Configuration;

/// <summary>
/// 一个配置源条目：名称 + 叠加顺序 + 配置视图。
/// </summary>
/// <remarks>
/// <para>
/// 引擎把多个来源按 <see cref="Order"/> 升序叠加，后者覆盖前者。
/// 这与 Spring 的 <c>PropertySource</c> 顺序语义一致：<b>后加载的优先</b>。
/// </para>
/// <para>
/// 来源可以是文件、内嵌资源、自定义 <see cref="Abstractions.IConfigurationView"/> 实现，
/// 或环境变量。来源之间的差异全部收敛在「谁提供这个视图」上，叠加逻辑本身不区分来源类型。
/// </para>
/// </remarks>
public sealed class ConfigurationSourceEntry
{
    /// <summary>创建实例。</summary>
    /// <param name="name">来源名，用于诊断输出，例如 <c>appsettings.json</c>。</param>
    /// <param name="order">叠加顺序，值小者先加载（优先级低）。</param>
    /// <param name="view">配置视图。</param>
    public ConfigurationSourceEntry(string name, int order, Abstractions.IConfigurationView view)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(view);

        Name = name;
        Order = order;
        View = view;
    }

    /// <summary>来源名，用于诊断与错误消息。</summary>
    public string Name { get; }

    /// <summary>叠加顺序，值小者先加载。</summary>
    public int Order { get; }

    /// <summary>该来源提供的配置视图。</summary>
    public Abstractions.IConfigurationView View { get; }

    /// <summary>返回便于日志使用的文本。</summary>
    /// <returns>形如 <c>appsettings.json (order 0)</c> 的文本。</returns>
    public override string ToString() => $"{Name} (order {Order})";
}
