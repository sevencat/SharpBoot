using System.Diagnostics;
using System.Text;
using SharpBoot.Abstractions;

namespace SharpBoot.Metadata;

/// <summary>一个被扫描的组件最终是注册还是跳过。</summary>
public enum RegistrationDecision
{
    /// <summary>已注册。</summary>
    Registered = 0,

    /// <summary>因条件、profile 或排除而跳过。</summary>
    Skipped = 1,
}

/// <summary>
/// 装配报告中的一行：一个类型及其最终去向。
/// </summary>
public sealed class RegistrationEntry
{
    /// <summary>类型。</summary>
    public required Type Type { get; init; }

    /// <summary>诊断名称（bean 名或类型名）。</summary>
    public required string DisplayName { get; init; }

    /// <summary>最终决定。</summary>
    public RegistrationDecision Decision { get; init; }

    /// <summary>来源。</summary>
    public RegistrationSource Source { get; init; } = RegistrationSource.Component;

    /// <summary>暴露的服务键。</summary>
    public IReadOnlyList<ServiceKey> Services { get; init; } = [];

    /// <summary>生命周期。</summary>
    public BeanLifetime Lifetime { get; init; } = BeanLifetime.Singleton;

    /// <summary>注入点数量（构造参数 + 属性 + 字段）。</summary>
    public int InjectionPointCount { get; init; }

    /// <summary>跳过或特殊处理的原因；已正常注册时为 <see langword="null"/>。</summary>
    public string? Reason { get; init; }

    /// <summary>注册顺序；跳过项为 -1。</summary>
    public int Order { get; init; } = -1;

    /// <summary>返回便于日志使用的单行文本。</summary>
    /// <returns>形如 <c>[12] OrderService -&gt; IOrderService, orderService (Singleton, 3 注入点)</c> 的文本。</returns>
    public override string ToString()
    {
        if (Decision == RegistrationDecision.Skipped)
        {
            return $"[-] {DisplayName} 跳过：{Reason}";
        }

        var services = Services.Count == 0
            ? "<无服务>"
            : string.Join(", ", Services.Select(static key => key.Name is null
                ? key.ServiceType.Name
                : $"{key.ServiceType.Name}#{key.Name}"));

        return $"[{Order}] {DisplayName} -> {services} ({Lifetime}, {InjectionPointCount} 注入点)";
    }
}

/// <summary>
/// 一个被扫描的程序集的统计。
/// </summary>
public sealed class ScannedAssemblyInfo
{
    /// <summary>程序集名。</summary>
    public required string Name { get; init; }

    /// <summary>枚举到的类型总数。</summary>
    public int TypeCount { get; init; }

    /// <summary>其中被识别为组件（含配置类、切面、绑定类）的数量。</summary>
    public int ComponentCount { get; init; }

    /// <summary>该程序集贡献的自动配置数量。</summary>
    public int AutoConfigurationCount { get; init; }

    /// <summary>返回便于日志使用的文本。</summary>
    /// <returns>形如 <c>MyApp (142 types, 37 components)</c> 的文本。</returns>
    public override string ToString()
        => $"{Name} ({TypeCount} types, {ComponentCount} components)";
}

/// <summary>
/// 装配报告：把「扫描与装配过程中发生了什么」完整记录下来。
/// </summary>
/// <remarks>
/// <para>
/// 与 <see cref="SharpBootDiagnostic"/> 的分工：诊断只记「有问题的」事件，
/// 报告记录「全部决策」，包括正常注册、被跳过的候选与其原因。
/// </para>
/// <para>
/// 通过 <c>ScanOptions.CollectReport = true</c> 打开。默认关闭，因为它需要额外保留
/// 每条决策的文本描述；日志（<see cref="ISharpBootLogger"/>）则始终可用且不额外持有内存。
/// </para>
/// </remarks>
public sealed class RegistrationReport
{
    /// <summary>后端名称；扫描阶段还不知道时为 <see langword="null"/>。</summary>
    public string? BackendName { get; init; }

    /// <summary>被扫描的程序集及统计。</summary>
    public IReadOnlyList<ScannedAssemblyInfo> Assemblies { get; init; } = [];

    /// <summary>限定的命名空间前缀。</summary>
    public IReadOnlyList<string> NamespacePrefixes { get; init; } = [];

    /// <summary>已激活的 profile。</summary>
    public IReadOnlyList<string> ActiveProfiles { get; init; } = [];

    /// <summary>已注册的组件，按最终注册顺序。</summary>
    public IReadOnlyList<RegistrationEntry> Registered { get; init; } = [];

    /// <summary>被跳过的候选及其原因。</summary>
    public IReadOnlyList<RegistrationEntry> Skipped { get; init; } = [];

    /// <summary>已排序的自动配置类名。</summary>
    public IReadOnlyList<string> AutoConfigurations { get; init; } = [];

    /// <summary>被排除的自动配置类名。</summary>
    public IReadOnlyList<string> ExcludedAutoConfigurations { get; init; } = [];

    /// <summary>扫描耗时。</summary>
    public TimeSpan ScanDuration { get; init; }

    /// <summary>扫描期诊断。</summary>
    public IReadOnlyList<SharpBootDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>渲染成便于人阅读的多行文本。</summary>
    /// <returns>可直接写入日志或控制台的报告文本。</returns>
    public string ToText()
    {
        var builder = new StringBuilder(2048);
        builder.AppendLine("==== SharpBoot 装配报告 ====");

        if (BackendName is not null)
        {
            builder.Append("后端: ").AppendLine(BackendName);
        }

        builder.Append("Profile: ")
            .AppendLine(ActiveProfiles.Count == 0 ? "<无>" : string.Join(", ", ActiveProfiles));
        builder.Append("命名空间: ")
            .AppendLine(NamespacePrefixes.Count == 0 ? "<不限>" : string.Join(", ", NamespacePrefixes));

        builder.Append("程序集: ").Append(Assemblies.Count).AppendLine(" 个");
        foreach (var assembly in Assemblies)
        {
            builder.Append("  ").AppendLine(assembly.ToString());
        }

        builder.Append("已注册: ").Append(Registered.Count).AppendLine(" 个");
        foreach (var entry in Registered)
        {
            builder.Append("  ").AppendLine(entry.ToString());
        }

        if (Skipped.Count > 0)
        {
            builder.Append("已跳过: ").Append(Skipped.Count).AppendLine(" 个");
            foreach (var entry in Skipped)
            {
                builder.Append("  ").AppendLine(entry.ToString());
            }
        }

        if (AutoConfigurations.Count > 0)
        {
            builder.Append("自动配置: ").Append(AutoConfigurations.Count).AppendLine(" 个（已排序）");
            for (var i = 0; i < AutoConfigurations.Count; i++)
            {
                builder.Append("  ").Append(i + 1).Append(". ").AppendLine(AutoConfigurations[i]);
            }
        }

        if (ExcludedAutoConfigurations.Count > 0)
        {
            builder.Append("已排除自动配置: ").AppendLine(string.Join(", ", ExcludedAutoConfigurations));
        }

        if (Diagnostics.Count > 0)
        {
            builder.Append("诊断: ").Append(Diagnostics.Count).AppendLine(" 条");
            foreach (var diagnostic in Diagnostics)
            {
                builder.Append("  ").AppendLine(diagnostic.ToString());
            }
        }

        builder.Append("耗时: 扫描 ")
            .Append(ScanDuration.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
            .AppendLine(" ms");

        return builder.ToString();
    }

    /// <summary>返回便于日志使用的一行摘要。</summary>
    /// <returns>形如 <c>注册 37 个组件，跳过 2 个，自动配置 4 个，耗时 12.3 ms</c> 的文本。</returns>
    public override string ToString()
        => $"注册 {Registered.Count} 个组件，跳过 {Skipped.Count} 个，"
            + $"自动配置 {AutoConfigurations.Count} 个，"
            + $"耗时 {ScanDuration.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)} ms";

    /// <summary>开始计时，供扫描器内部使用。</summary>
    /// <returns>计时器。</returns>
    internal static Stopwatch StartTimer() => Stopwatch.StartNew();
}
