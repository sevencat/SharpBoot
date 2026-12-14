using SharpBoot.Attributes;

namespace SharpBoot.Tests.Configuration.DotEnvSamples;

/// <summary>使用占位符的组件（独立命名空间，避免全程序集扫描触发其它测试夹具）。</summary>
[Component]
public sealed class EnvSettings
{
    /// <summary>名称。</summary>
    [Value("${app.name}")]
    public string Name { get; set; } = string.Empty;

    /// <summary>端口。</summary>
    [Value("${app.port}")]
    public int Port { get; set; }
}
