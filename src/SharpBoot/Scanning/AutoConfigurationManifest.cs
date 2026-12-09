using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Scanning;

/// <summary>
/// 自动配置清单的读取器。
/// </summary>
/// <remarks>
/// <para>
/// 约定：程序集内嵌资源名为 <c>SharpBoot.imports</c>，每行一个类型全名，
/// <c>#</c> 开头或空行忽略。这与 Spring Boot 的 <c>AutoConfiguration.imports</c> 语义一致。
/// </para>
/// <para>
/// 为什么用资源清单而不是扫描类型：自动配置类通常带很宽的条件（「没有就补一个默认实现」），
/// 若被组件扫描到，会与用户注册产生顺序竞争。<b>显式清单保证了「先用户、后自动配置」的顺序</b>，
/// 也让程序集可以带自动配置而不被扫描范围意外包含。
/// </para>
/// <para>
/// 把清单作为 <c>EmbeddedResource</c> 加进项目：
/// <c>&lt;EmbeddedResource Include="SharpBoot.imports" /&gt;</c>。
/// </para>
/// </remarks>
public static class AutoConfigurationManifest
{
    /// <summary>约定的内嵌资源名。</summary>
    public const string ResourceName = "SharpBoot.imports";

    /// <summary>
    /// 读取指定程序集的自动配置清单。
    /// </summary>
    /// <param name="assembly">程序集。</param>
    /// <param name="diagnostics">可选诊断输出。</param>
    /// <returns>清单里声明的自动配置类型，按文件出现顺序。</returns>
    /// <remarks>资源不存在时返回空列表，不报错——普通程序集没有自动配置是正常的。</remarks>
    [RequiresUnreferencedCode("按名称解析类型无法被裁剪器跟踪；本框架不承诺裁剪兼容。")]
    public static IReadOnlyList<Type> Read(Assembly assembly, List<SharpBootDiagnostic>? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var resourceName = FindResourceName(assembly);
        if (resourceName is null)
        {
            return [];
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            diagnostics?.Add(new SharpBootDiagnostic
            {
                Level = SharpBootDiagnosticLevel.Warning,
                Code = DiagnosticCodes.AutoConfigurationManifestInvalid,
                Message = $"程序集 {assembly.GetName().Name} 声明了 {ResourceName} 但无法读取流。",
            });
            return [];
        }

        using var reader = new StreamReader(stream);
        return Parse(reader, assembly, diagnostics);
    }

    private static IReadOnlyList<Type> Parse(
        TextReader reader,
        Assembly owner,
        List<SharpBootDiagnostic>? diagnostics)
    {
        var result = new List<Type>();
        var lineNumber = 0;

        while (reader.ReadLine() is { } rawLine)
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var type = owner.GetType(line, throwOnError: false);
            if (type is null)
            {
                diagnostics?.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Error,
                    Code = DiagnosticCodes.AutoConfigurationManifestInvalid,
                    Message = $"{owner.GetName().Name} 的 {ResourceName} 第 {lineNumber} 行："
                        + $"找不到类型 {line}。",
                });
                continue;
            }

            if (type.GetCustomAttribute<AutoConfigurationAttribute>(inherit: false) is null)
            {
                diagnostics?.Add(new SharpBootDiagnostic
                {
                    Level = SharpBootDiagnosticLevel.Warning,
                    Code = DiagnosticCodes.AutoConfigurationManifestInvalid,
                    Message = $"{owner.GetName().Name} 的 {ResourceName} 第 {lineNumber} 行："
                        + $"{line} 未标注 [AutoConfiguration]，已忽略。",
                    Source = type,
                });
                continue;
            }

            if (!result.Contains(type))
            {
                result.Add(type);
            }
        }

        return result;
    }

    private static string? FindResourceName(Assembly assembly)
    {
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (name == ResourceName || name.EndsWith("." + ResourceName, StringComparison.Ordinal))
            {
                return name;
            }
        }

        return null;
    }
}
