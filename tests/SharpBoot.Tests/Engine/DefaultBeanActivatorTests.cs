using SharpBoot.Abstractions;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Metadata;
using SharpBoot.Scanning;
using SharpBoot.Tests.Engine.Samples;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// 默认激活器的行为规格：构造注入、成员注入、注入方法、延迟/工厂/集合解析、循环依赖。
/// </summary>
public sealed class DefaultBeanActivatorTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    private static (IContainer Container, DefaultBeanActivator Activator, ScanResult Scan) Build()
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(DefaultBeanActivatorTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        Assert.DoesNotContain(
            scan.Diagnostics,
            d => d.Level == SharpBootDiagnosticLevel.Error
                && d.Source?.Namespace?.StartsWith(SampleNamespace, StringComparison.Ordinal) == true);

        var configuration = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app.name"] = "booking",
        });

        var activator = new DefaultBeanActivator(new PlaceholderPropertyResolver(configuration));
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
                IsOpenGeneric = descriptor.IsOpenGeneric,
                Descriptor = descriptor,
            });
        }

        return (backend.Build(), activator, scan);
    }

    [Fact]
    public void 构造器参数完成注入_含名称限定与配置值()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var consumer = container.Resolve<Consumer>();

            Assert.Equal("alpha", consumer.Multi.Id);
            Assert.Equal("booking", consumer.Name);
            Assert.Equal(1234, consumer.Port);
        }
    }

    [Fact]
    public void 属性_字段与注入方法都被执行()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var consumer = container.Resolve<Consumer>();

            Assert.NotNull(consumer.Single);
            Assert.Equal("beta", consumer.MultiField?.Id);
            Assert.NotNull(consumer.FromMethod);
        }
    }

    [Fact]
    public void Lazy与ObjectFactory延迟解析到同一实例()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var consumer = container.Resolve<Consumer>();

            Assert.NotNull(consumer.LazySingle);
            Assert.NotNull(consumer.Factory);
            Assert.True(consumer.LazySingle!.IsValueCreated == false);

            var viaLazy = consumer.LazySingle.Value;
            var viaFactory = consumer.Factory!.GetObject();

            Assert.Same(viaLazy, viaFactory);
            Assert.Same(container.Resolve<ISingleService>(), viaLazy);
        }
    }

    [Fact]
    public void 集合注入拿到全部实现()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var consumer = container.Resolve<Consumer>();
            var ids = consumer.AllMulti!.Select(m => m.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();

            Assert.Equal(new[] { "alpha", "beta" }, ids);
        }
    }

    [Fact]
    public void 非必填且解析不唯一时注入null()
    {
        var (container, _, _) = Build();

        using (container)
        {
            Assert.Null(container.Resolve<Consumer>().Ambiguous);
        }
    }

    [Fact]
    public void 属性环也被判定为循环依赖()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var error = Assert.Throws<CircularDependencyException>(() => container.Resolve<PropertyCycleA>());

            Assert.Contains(nameof(PropertyCycleA), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void 构造器环抛出循环依赖并给出链路()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var error = Assert.Throws<CircularDependencyException>(() => container.Resolve<CtorCycleA>());

            Assert.Contains(nameof(CtorCycleA), error.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(CtorCycleB), error.Message, StringComparison.Ordinal);
            Assert.Equal(2, error.Chain.Count(t => t == nameof(CtorCycleA)));
        }
    }

    [Fact]
    public void 缺少必填依赖时抛出带成员名的异常()
    {
        var (container, _, _) = Build();

        using (container)
        {
            var error = Assert.Throws<InjectionException>(() => container.Resolve<NeedsMissing>());

            Assert.Contains(nameof(NeedsMissing), error.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(IComparable), error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Bean方法通过激活器创建实例()
    {
        var (container, _, scan) = Build();

        using (container)
        {
            Assert.Contains(scan.Components, d => d.FactoryMethod is not null);

            // @Bean 方法按名与按类型都应可解析，且是同一单例。
            var byName = container.Resolve<IProducedService>("fromMethod");
            var byType = container.Resolve<IProducedService>();

            Assert.Equal("produced", byName.Id);
            Assert.Same(byName, byType);
        }
    }

    [Fact]
    public void 同一单例在多次解析时保持同一实例()
    {
        var (container, _, _) = Build();

        using (container)
        {
            Assert.Same(container.Resolve<Consumer>(), container.Resolve<Consumer>());
        }
    }

    [Fact]
    public void 激活失败后不残留激活状态()
    {
        var (container, _, _) = Build();

        using (container)
        {
            _ = container.Resolve<Consumer>();
            Assert.ThrowsAny<Exception>(() => container.Resolve<PropertyCycleA>());

            // 失败的解析不应污染帧栈：后续解析仍能正常完成。
            Assert.NotNull(container.Resolve<Consumer>());
        }
    }
}
