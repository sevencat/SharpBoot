using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;
using SharpBoot.Scanning;
using SharpBoot.Tests.External;

namespace SharpBoot.Tests.Scanning;

/// <summary>
/// <c>[EnableConfigurationProperties]</c> 把扫描范围之外的类型补成绑定组件。
/// </summary>
public sealed class ExplicitConfigurationPropertiesTests
{
    /// <summary>既在扫描范围内、又被显式声明的配置类型，用于验证不会重复注册。</summary>
    [ConfigurationProperties("both")]
    public sealed class BothWayOptions
    {
        /// <summary>值。</summary>
        public string? Value { get; set; }
    }

    /// <summary>声明要绑定的配置类型：两个在扫描范围外，一个在范围内。</summary>
    [Configuration]
    [EnableConfigurationProperties(typeof(ExplicitOptions), typeof(NotBindableOptions), typeof(BothWayOptions))]
    public sealed class ExplicitHost
    {
    }

    private static ScanResult Scan()
        => ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ExplicitConfigurationPropertiesTests).Assembly],
            NamespacePrefixes = ["SharpBoot.Tests.Scanning"],
        });

    [Fact]
    public void 显式声明的配置类型被补成绑定组件()
    {
        var result = Scan();

        var descriptor = Assert.Single(result.Components, d => d.ImplementationType == typeof(ExplicitOptions));

        Assert.Equal("explicit", descriptor.ConfigurationPrefix);
        Assert.Equal(RegistrationSource.ConfigurationProperties, descriptor.Source);
        Assert.Contains(ServiceKey.Of<ExplicitOptions>(), descriptor.Services);
    }

    [Fact]
    public void 没有标注注解的类型被忽略并告警()
    {
        var result = Scan();

        Assert.DoesNotContain(result.Components, d => d.ImplementationType == typeof(NotBindableOptions));
        Assert.Contains(
            result.Diagnostics,
            d => d.Code == DiagnosticCodes.ConfigurationBindingFailed
                && d.Source == typeof(NotBindableOptions));
    }

    [Fact]
    public void 已在扫描范围内的绑定类不会重复注册()
    {
        var result = Scan();

        Assert.Single(result.Components, d => d.ImplementationType == typeof(BothWayOptions));
    }
}
