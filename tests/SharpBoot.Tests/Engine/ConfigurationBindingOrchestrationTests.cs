using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Metadata;
using SharpBoot.Scanning;

namespace SharpBoot.Tests.Engine.Samples;

/// <summary>被 <c>[ConfigurationProperties]</c> 绑定的存储配置。</summary>
[ConfigurationProperties("storage")]
public sealed class StorageBindingOptions
{
    /// <summary>根路径。</summary>
    public string? Root { get; set; }

    /// <summary>重试次数。</summary>
    public int RetryCount { get; set; }

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>允许的主机。</summary>
    public List<string>? Hosts { get; set; }
}

/// <summary>绑定失败时不中止启动的配置。</summary>
[ConfigurationProperties("lenient", ValidateOnStart = false)]
public sealed class LenientOptions
{
    /// <summary>必须能转换的整数。</summary>
    public int Port { get; set; }
}

/// <summary>使用配置绑定的组件：验证绑定产物可被注入。</summary>
[Component]
public sealed class StorageConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="options">绑定的配置。</param>
    public StorageConsumer(StorageBindingOptions options)
    {
        Options = options;
    }

    /// <summary>绑定的配置。</summary>
    public StorageBindingOptions Options { get; }
}

/// <summary>
/// 配置绑定编排：绑定类由配置构造、可被注入、失败按 ValidateOnStart 决定是否中止。
/// </summary>
public sealed class ConfigurationBindingOrchestrationTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static (IContainer Container, ScanResult Scan) Build(
        IReadOnlyList<KeyValuePair<string, string?>> values,
        ISharpBootDiagnostics? diagnostics = null)
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ConfigurationBindingOrchestrationTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        var view = new InMemoryConfigurationView(values);
        var resolver = new PlaceholderPropertyResolver(view);
        var activator = new DefaultBeanActivator(resolver, view, diagnostics);
        var backend = new SharpBootContainerBackend(activator);

        foreach (var descriptor in scan.Components)
        {
            backend.Register(new BeanRegistration
            {
                ImplementationType = descriptor.ImplementationType,
                Services = descriptor.Services,
                Lifetime = descriptor.Lifetime,
                IsPrimary = descriptor.IsPrimary,
                IsLazy = descriptor.IsLazy,
                Descriptor = descriptor,
            });
        }

        return (backend.Build(), scan);
    }

    private static Dictionary<string, string?> ValidValues() => new(StringComparer.Ordinal)
    {
        ["storage:root"] = "/data",
        ["storage:retryCount"] = "3",
        ["storage:hosts"] = "a,b",
    };

    [Fact]
    public void 扫描时记录绑定前缀与校验开关()
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ConfigurationBindingOrchestrationTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        var storage = scan.Components.Single(d => d.ImplementationType == typeof(StorageBindingOptions));
        Assert.Equal("storage", storage.ConfigurationPrefix);
        Assert.True(storage.ConfigurationValidateOnStart);
        Assert.Equal(RegistrationSource.ConfigurationProperties, storage.Source);

        var lenient = scan.Components.Single(d => d.ImplementationType == typeof(LenientOptions));
        Assert.Equal("lenient", lenient.ConfigurationPrefix);
        Assert.False(lenient.ConfigurationValidateOnStart);
    }

    [Fact]
    public void 绑定类由配置构造并注册为单例()
    {
        var (container, _) = Build([.. ValidValues()]);

        using (container)
        {
            var options = container.Resolve<StorageBindingOptions>();

            Assert.Equal("/data", options.Root);
            Assert.Equal(3, options.RetryCount);
            Assert.True(options.Enabled);
            Assert.Equal(["a", "b"], options.Hosts);
            Assert.Same(options, container.Resolve<StorageBindingOptions>());
        }
    }

    [Fact]
    public void 绑定产物可被其它组件注入()
    {
        var (container, _) = Build([.. ValidValues()]);

        using (container)
        {
            var consumer = container.Resolve<StorageConsumer>();

            Assert.Equal("/data", consumer.Options.Root);
            Assert.Same(container.Resolve<StorageBindingOptions>(), consumer.Options);
        }
    }

    [Fact]
    public void 前缀缺失且ValidateOnStart时激活失败()
    {
        var (container, _) = Build([]);

        using (container)
        {
            var error = Assert.Throws<InjectionException>(() => container.Resolve<StorageBindingOptions>());

            Assert.Contains("storage", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void 转换失败且ValidateOnStart时激活失败()
    {
        var (container, _) = Build([KeyValuePair.Create<string, string?>("storage:retryCount", "abc")]);

        using (container)
        {
            var error = Assert.Throws<InjectionException>(() => container.Resolve<StorageBindingOptions>());

            Assert.Contains("retryCount", error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void 关闭ValidateOnStart时绑定失败只记警告并返回默认实例()
    {
        var diagnostics = new CollectingDiagnostics();
        var (container, _) = Build([KeyValuePair.Create<string, string?>("lenient:port", "abc")], diagnostics);

        using (container)
        {
            var options = container.Resolve<LenientOptions>();

            Assert.Equal(0, options.Port);
            Assert.Contains(diagnostics.Items, d => d.Code == DiagnosticCodes.ConfigurationBindingFailed);
            Assert.All(
                diagnostics.Items.Where(d => d.Code == DiagnosticCodes.ConfigurationBindingFailed),
                d => Assert.Equal(SharpBootDiagnosticLevel.Warning, d.Level));
        }
    }

    [Fact]
    public void ValidateOnStart失败时诊断级别为Error()
    {
        var diagnostics = new CollectingDiagnostics();
        var (container, _) = Build([], diagnostics);

        using (container)
        {
            Assert.ThrowsAny<Exception>(() => container.Resolve<StorageBindingOptions>());
        }

        Assert.Contains(
            diagnostics.Items,
            d => d.Code == DiagnosticCodes.ConfigurationBindingFailed
                && d.Level == SharpBootDiagnosticLevel.Error);
    }

    [Fact]
    public void 缺少配置视图时给出可操作的错误()
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ConfigurationBindingOrchestrationTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        var resolver = new PlaceholderPropertyResolver(InMemoryConfigurationView.Empty);
        var activator = new DefaultBeanActivator(resolver, configuration: null, diagnostics: null);
        var backend = new SharpBootContainerBackend(activator);

        foreach (var descriptor in scan.Components.Where(d => d.ImplementationType == typeof(StorageBindingOptions)))
        {
            backend.Register(new BeanRegistration
            {
                ImplementationType = descriptor.ImplementationType,
                Services = descriptor.Services,
                Descriptor = descriptor,
            });
        }

        using var container = backend.Build();
        var error = Assert.Throws<ActivationException>(() => container.Resolve<StorageBindingOptions>());

        Assert.Contains("IConfigurationView", error.Message, StringComparison.Ordinal);
    }

    private sealed class CollectingDiagnostics : ISharpBootDiagnostics
    {
        public List<SharpBootDiagnostic> Items { get; } = [];

        public void Write(SharpBootDiagnostic diagnostic) => Items.Add(diagnostic);
    }
}
