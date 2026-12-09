using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Scanning;

/// <summary>
/// 自动配置的排序器：按 <c>[AutoConfigureOrder]</c>、<c>before</c>/<c>after</c> 排出注册顺序。
/// </summary>
/// <remarks>
/// <para>
/// 排序优先级（由高到低）：
/// </para>
/// <list type="number">
/// <item><see cref="AutoConfigureOrderAttribute.Order"/>，值小者在前；</item>
/// <item><c>[AutoConfigureBefore]</c> / <c>[AutoConfigureAfter]</c> 声明的相对顺序；</item>
/// <item>清单文件中的出现顺序（保持稳定）。</item>
/// </list>
/// <para>
/// 这是一个带优先级的拓扑排序：先按 order 分组，组内按 before/after 约束排序，
/// 同组同优先级时保持清单顺序。检测到环时报 <see cref="DiagnosticCodes.AutoConfigurationCycle"/>
/// 并退化为稳定顺序，而不是让启动失败——排序错了顶多是引导顺序不理想，
/// 不该阻止应用启动。
/// </para>
/// </remarks>
public static class AutoConfigurationSorter
{
    /// <summary>
    /// 对自动配置类型排序。
    /// </summary>
    /// <param name="types">从清单读到的类型，按文件出现顺序。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    /// <returns>排好序的类型列表。</returns>
    [RequiresUnreferencedCode("读取注解需要完整元数据；本框架不承诺裁剪兼容。")]
    public static IReadOnlyList<Type> Sort(IReadOnlyList<Type> types, List<SharpBootDiagnostic>? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (types.Count <= 1)
        {
            return types;
        }

        var nodes = types.Select((type, index) => CreateNode(type, index)).ToList();
        var byName = new Dictionary<string, AutoConfigurationNode>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            byName[node.Name] = node;
            byName[node.FullName] = node;
        }

        // 建立「必须在我之前」的边：after 表示对方先，before 表示我先。
        foreach (var node in nodes)
        {
            foreach (var prerequisite in node.After)
            {
                if (byName.TryGetValue(prerequisite, out var target) && target != node)
                {
                    node.Incoming.Add(target);
                    target.Outgoing.Add(node);
                }
            }

            foreach (var successor in node.Before)
            {
                if (byName.TryGetValue(successor, out var target) && target != node)
                {
                    node.Outgoing.Add(target);
                    target.Incoming.Add(node);
                }
            }
        }

        var sorted = TopologicalSort(nodes, diagnostics);
        return sorted.Select(static node => node.Type).ToList();
    }

    private static AutoConfigurationNode CreateNode(Type type, int index)
    {
        var attribute = type.GetCustomAttribute<AutoConfigurationAttribute>(inherit: false);
        var name = attribute?.Name ?? type.FullName ?? type.Name;

        var after = new HashSet<string>(StringComparer.Ordinal);
        var before = new HashSet<string>(StringComparer.Ordinal);

        AddNames(attribute?.After, after);
        AddNames(attribute?.Before, before);

        foreach (var extra in type.GetCustomAttributes<AutoConfigureAfterAttribute>(inherit: false))
        {
            AddNames(extra.Types, after);
            after.UnionWith(extra.Names);
        }

        foreach (var extra in type.GetCustomAttributes<AutoConfigureBeforeAttribute>(inherit: false))
        {
            AddNames(extra.Types, before);
            before.UnionWith(extra.Names);
        }

        return new AutoConfigurationNode
        {
            Type = type,
            Name = name,
            FullName = type.FullName ?? type.Name,
            Order = type.GetCustomAttribute<AutoConfigureOrderAttribute>(inherit: false)?.Order ?? 0,
            Index = index,
            After = after,
            Before = before,
        };
    }

    private static void AddNames(Type[]? types, HashSet<string> sink)
    {
        if (types is null)
        {
            return;
        }

        foreach (var type in types)
        {
            sink.Add(type.FullName ?? type.Name);
            sink.Add(type.Name);
        }
    }

    private static List<AutoConfigurationNode> TopologicalSort(
        List<AutoConfigurationNode> nodes,
        List<SharpBootDiagnostic>? diagnostics)
    {
        // 就绪队列按 (Order, Index) 排序，保证输出稳定且尊重 AutoConfigureOrder。
        var ready = new List<AutoConfigurationNode>(
            nodes.Where(static node => node.Incoming.Count == 0));

        var result = new List<AutoConfigurationNode>(nodes.Count);
        var remaining = new HashSet<AutoConfigurationNode>(nodes);

        while (ready.Count > 0)
        {
            ready.Sort(CompareNodes);
            var current = ready[0];
            ready.RemoveAt(0);

            if (!remaining.Remove(current))
            {
                continue;
            }

            result.Add(current);

            foreach (var successor in current.Outgoing)
            {
                successor.Incoming.Remove(current);
                if (successor.Incoming.Count == 0 && remaining.Contains(successor))
                {
                    ready.Add(successor);
                }
            }
        }

        if (remaining.Count > 0)
        {
            // 有环：按 (Order, Index) 补齐剩余项，保证不丢配置。
            diagnostics?.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.AutoConfigurationCycle,
                Message = "自动配置的 before/after 声明存在环，已按稳定顺序回退："
                    + string.Join(", ", remaining.OrderBy(node => node.Index).Select(node => node.Name)),
            });

            result.AddRange(remaining.OrderBy(static node => node.Order).ThenBy(static node => node.Index));
        }

        return result;
    }

    private static int CompareNodes(AutoConfigurationNode left, AutoConfigurationNode right)
    {
        var byOrder = left.Order.CompareTo(right.Order);
        return byOrder != 0 ? byOrder : left.Index.CompareTo(right.Index);
    }

    private sealed class AutoConfigurationNode
    {
        public required Type Type { get; init; }

        public required string Name { get; init; }

        public required string FullName { get; init; }

        public int Order { get; init; }

        public int Index { get; init; }

        public required HashSet<string> After { get; init; }

        public required HashSet<string> Before { get; init; }

        public HashSet<AutoConfigurationNode> Incoming { get; } = [];

        public HashSet<AutoConfigurationNode> Outgoing { get; } = [];
    }
}
