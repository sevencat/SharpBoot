using SharpBoot.Attributes;

namespace SharpBoot.Tests.External;

/// <summary>扫描范围之外的配置类型，只能靠显式声明引入。</summary>
[ConfigurationProperties("explicit")]
public sealed class ExplicitOptions
{
    /// <summary>值。</summary>
    public string? Value { get; set; }
}

/// <summary>扫描范围之外、且没有绑定注解的类型。</summary>
public sealed class NotBindableOptions
{
}
