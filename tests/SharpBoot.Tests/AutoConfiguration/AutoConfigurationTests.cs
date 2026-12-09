using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Scanning;
using SharpBoot.Tests.AutoConfiguration.Samples;

namespace SharpBoot.Tests.AutoConfiguration;

/// <summary>
/// 自动配置清单的读取、排序、排除，以及「不参与组件扫描」的约定。
/// </summary>
public sealed class AutoConfigurationTests
{
    private static ScanResult Scan(params Type[] excluded)
        => ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(AutoConfigurationTests).Assembly],
            NamespacePrefixes = ["SharpBoot.Tests.AutoConfiguration.Samples"],
            ExcludedAutoConfigurations = excluded,
        });

    [Fact]
    public void 清单声明的自动配置被读入并保持去重()
    {
        var result = Scan();

        Assert.Contains(typeof(CoreAutoConfiguration), result.AutoConfigurations);
        Assert.Contains(typeof(LateAutoConfiguration), result.AutoConfigurations);
        Assert.Contains(typeof(EarlyAutoConfiguration), result.AutoConfigurations);
        Assert.Equal(result.AutoConfigurations.Distinct().Count(), result.AutoConfigurations.Count);
    }

    [Fact]
    public void 清单里的无效条目产生诊断()
    {
        var result = Scan();

        var manifestErrors = result.Diagnostics
            .Where(d => d.Code == DiagnosticCodes.AutoConfigurationManifestInvalid)
            .ToList();

        // 未标注 [AutoConfiguration] 的类型与不存在的类型各一条。
        Assert.Equal(2, manifestErrors.Count);
        Assert.Contains(manifestErrors, d => d.Message.Contains("NotAnAutoConfiguration", StringComparison.Ordinal));
        Assert.Contains(manifestErrors, d => d.Message.Contains("DoesNotExist", StringComparison.Ordinal));
    }

    [Fact]
    public void AutoConfigureOrder优先于before与after()
    {
        var result = Scan();

        Assert.Equal(typeof(HighestPriorityAutoConfiguration), result.AutoConfigurations[0]);
    }

    [Fact]
    public void Before与After约束被满足()
    {
        var result = Scan();
        var order = result.AutoConfigurations.ToList();

        var early = order.IndexOf(typeof(EarlyAutoConfiguration));
        var core = order.IndexOf(typeof(CoreAutoConfiguration));
        var late = order.IndexOf(typeof(LateAutoConfiguration));

        Assert.True(early >= 0 && late >= 0 && core >= 0);
        Assert.True(early < late, "Early 声明了 before Late");
        Assert.True(core < late, "Late 声明了 after Core");
    }

    [Fact]
    public void 排序结果在多次扫描间保持稳定()
    {
        var first = Scan().AutoConfigurations;
        var second = Scan().AutoConfigurations;

        Assert.Equal(first, second);
    }

    [Fact]
    public void 自动配置之间存在环时给出诊断并退化为稳定顺序()
    {
        var result = Scan();

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.AutoConfigurationCycle);
        Assert.Contains(typeof(CycleAAutoConfiguration), result.AutoConfigurations);
        Assert.Contains(typeof(CycleBAutoConfiguration), result.AutoConfigurations);
    }

    [Fact]
    public void 自动配置类不会被组件扫描注册()
    {
        var result = Scan();

        Assert.DoesNotContain(result.Components, d => d.ImplementationType == typeof(CoreAutoConfiguration));
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.AutoConfigurationScanned);
    }

    [Fact]
    public void 排除的自动配置不进入结果()
    {
        var result = Scan(typeof(LateAutoConfiguration));

        Assert.DoesNotContain(typeof(LateAutoConfiguration), result.AutoConfigurations);
        Assert.Contains(typeof(CoreAutoConfiguration), result.AutoConfigurations);
    }

    [Fact]
    public void 按类名排除同样生效()
    {
        var result = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(AutoConfigurationTests).Assembly],
            NamespacePrefixes = ["SharpBoot.Tests.AutoConfiguration.Samples"],
            ExcludedAutoConfigurationNames = [nameof(CoreAutoConfiguration)],
        });

        Assert.DoesNotContain(typeof(CoreAutoConfiguration), result.AutoConfigurations);
    }

    [Fact]
    public void 自动配置的Bean方法与用户注册分成两批()
    {
        var result = Scan();

        // 用户侧的组件在第一阶段，自动配置类的 @Bean 尚未展开。
        Assert.Contains(result.Components, d => d.ImplementationType == typeof(UserAutoService));
        Assert.DoesNotContain(result.Components, d => d.FactoryDeclaringType == typeof(CoreAutoConfiguration));
        Assert.Contains(typeof(CoreAutoConfiguration), result.AutoConfigurations);
    }

    [Fact]
    public void 摘要文本包含自动配置数量()
    {
        var text = Scan().ToString();

        Assert.Contains("auto-configurations", text, StringComparison.Ordinal);
    }
}
