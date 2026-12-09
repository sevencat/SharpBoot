using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Scanning;
using SharpBoot.Tests.Backend;
using SharpBoot.Tests.Engine.Samples;

namespace SharpBoot.Tests.Engine;

/// <summary>
/// <c>IEnumerable&lt;T&gt;</c> 注入在两种后端上的行为必须一致。
/// </summary>
/// <remarks>
/// 这里验证的是「注入点」而非容器 API：激活器把集合注入交给
/// <see cref="IContainer.ResolveAll"/>，因此后端只要在该方法上一致，
/// 构造器与成员位置的集合注入就必然一致。用后端 fixture 驱动，新增后端自动覆盖。
/// </remarks>
public sealed class CollectionInjectionTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Engine.Samples";

    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static IContainer Build(string backendName)
    {
        var scan = ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(CollectionInjectionTests).Assembly],
            NamespacePrefixes = [SampleNamespace],
        });

        var configuration = new InMemoryConfigurationView(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["app.name"] = "booking",
        });

        var activator = new DefaultBeanActivator(new PlaceholderPropertyResolver(configuration));
        var backend = BackendFixture.Get(backendName).CreateBackend(activator);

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

        return backend.Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 集合属性注入拿到全部实现且不含重复项(string backendName)
    {
        using var container = Build(backendName);

        var ids = container.Resolve<Consumer>().AllMulti!
            .Select(static service => service.Id)
            .ToArray();

        Assert.Equal(new[] { "alpha", "beta" }, ids);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 集合元素与按名解析指向同一实例(string backendName)
    {
        using var container = Build(backendName);

        var all = container.Resolve<Consumer>().AllMulti!.ToArray();

        Assert.Same(container.Resolve<IMultiService>("alpha"), all.Single(static s => s.Id == "alpha"));
        Assert.Same(container.Resolve<IMultiService>("beta"), all.Single(static s => s.Id == "beta"));
    }
}
