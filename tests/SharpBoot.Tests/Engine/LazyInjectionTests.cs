using SharpBoot.Abstractions;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Scanning;
using SharpBoot.Tests.Engine.Samples;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// <c>Lazy&lt;T&gt;</c> 注入的边界：构造器与属性位置、名称限定、缺失依赖、循环依赖。
/// </summary>
public sealed class LazyInjectionTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static IContainer Build()
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(LazyInjectionTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        var view = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app:name"] = "lazy",
        });

        var resolver = new PlaceholderPropertyResolver(view);
        var activator = new DefaultBeanActivator(resolver, view, diagnostics: null);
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

        return backend.Build();
    }

    [Fact]
    public void 属性注入的Lazy首次访问前不创建实例()
    {
        using var container = Build();
        var consumer = container.Resolve<Consumer>();

        Assert.NotNull(consumer.LazySingle);
        Assert.False(consumer.LazySingle!.IsValueCreated);

        _ = consumer.LazySingle.Value;
        Assert.True(consumer.LazySingle.IsValueCreated);
    }

    [Fact]
    public void 构造器注入的Lazy可用()
    {
        using var container = Build();
        var consumer = container.Resolve<LazyConstructorConsumer>();

        Assert.NotNull(consumer.Single);
        Assert.Equal(nameof(SingleService), consumer.Single.Value.Id);
    }

    [Fact]
    public void Lazy配合名称限定解析到指定实现()
    {
        using var container = Build();
        var consumer = container.Resolve<LazyConstructorConsumer>();

        Assert.Equal("beta", consumer.Named!.Value.Id);
    }

    [Fact]
    public void Lazy指向缺失依赖时首次访问才报错()
    {
        using var container = Build();
        var consumer = container.Resolve<LazyConstructorConsumer>();

        // 注入本身不报错——延迟解析的意义就在于此。
        Assert.NotNull(consumer.Missing);

        var error = Assert.ThrowsAny<Exception>(() => consumer.Missing!.Value);
        Assert.Contains("IComparable", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lazy多次访问只创建一次实例()
    {
        using var container = Build();
        var consumer = container.Resolve<LazyConstructorConsumer>();

        var first = consumer.Single.Value;
        var second = consumer.Single.Value;

        Assert.Same(first, second);
    }
}
