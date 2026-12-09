using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;
using SharpBoot.Scanning;
using SharpBoot.Tests.Scanning.Samples;

namespace SharpBoot.Tests.Scanning;

/// <summary>
/// 扫描器行为规格：服务推导、构造器与注入点、Bean 方法、Import、排序、诊断与切面。
/// </summary>
public sealed class ComponentScannerTests
{
    private static ScanResult Scan(params string[] activeProfiles) => ComponentScanner.Scan(new ScanOptions
    {
        Assemblies = [typeof(ComponentScannerTests).Assembly],
        NamespacePrefixes = ["SharpBoot.Tests.Scanning.Samples"],
        ActiveProfiles = activeProfiles,
    });

    private static ComponentDescriptor Find(ScanResult result, Type implementationType)
        => result.Components.Single(d => d.ImplementationType == implementationType
            && d.Source != RegistrationSource.BeanMethod);

    [Fact]
    public void 扫描只返回限定命名空间内的组件()
    {
        var result = Scan();

        Assert.All(result.Components, d =>
            Assert.StartsWith("SharpBoot.Tests.Scanning.Samples", d.ImplementationType.Namespace, StringComparison.Ordinal));
    }

    [Fact]
    public void 服务推导包含自身_接口_基类与名称键()
    {
        var descriptor = Find(Scan(), typeof(OrderRepository));

        Assert.Contains(ServiceKey.Of<OrderRepository>(), descriptor.Services);
        Assert.Contains(ServiceKey.Of<IClock>(), descriptor.Services);
        Assert.Contains(ServiceKey.Of<RepositoryBase>(), descriptor.Services);
        Assert.Contains(ServiceKey.Of<OrderRepository>("orderRepo"), descriptor.Services);
    }

    [Fact]
    public void 默认排除IDisposable类服务()
    {
        var descriptor = Find(Scan(), typeof(SystemClock));

        Assert.DoesNotContain(ServiceKey.Of<IDisposable>(), descriptor.Services);
    }

    [Fact]
    public void Scope覆盖组件注解的生命周期()
    {
        var result = Scan();

        Assert.Equal(BeanLifetime.Scoped, Find(result, typeof(OrderRepository)).Lifetime);
        Assert.Equal(BeanLifetime.Singleton, Find(result, typeof(SystemClock)).Lifetime);
    }

    [Fact]
    public void Lazy与Primary被识别()
    {
        var descriptor = Find(Scan(), typeof(PrimaryClock));

        Assert.True(descriptor.IsLazy);
        Assert.True(descriptor.IsPrimary);
    }

    [Fact]
    public void 构造器注入点保留Qualifier与Value()
    {
        var descriptor = Find(Scan(), typeof(InjectionSample));

        var constructorPoint = Assert.Single(
            descriptor.InjectionPoints,
            p => p.Kind == InjectionKind.ConstructorParameter && p.TargetType == typeof(IClock));
        Assert.Equal("orderRepo", constructorPoint.Qualifier);

        var valuePoint = Assert.Single(
            descriptor.InjectionPoints,
            p => p.Kind == InjectionKind.ConstructorParameter && p.TargetType == typeof(string));
        Assert.Equal("${app.name:demo}", valuePoint.ValueText);
        Assert.True(valuePoint.IsConfigurationValue);

        // Required 的语义是「解析失败是否报错」：只有显式 DefaultValue 或
        // IgnoreUnresolvablePlaceholders 才会让 Value 注入变为非必填。
        Assert.True(valuePoint.Required);
    }

    [Fact]
    public void 属性与字段注入点被收集_只读属性产生诊断()
    {
        var result = Scan();
        var descriptor = Find(result, typeof(InjectionSample));

        Assert.Contains(descriptor.InjectionPoints, p => p.Kind == InjectionKind.Property && p.Member.Name == "Secondary");
        Assert.Contains(descriptor.InjectionPoints, p => p.Kind == InjectionKind.Field && p.Member.Name == "Tertiary");
        Assert.Contains(descriptor.InjectionPoints, p => p.Kind == InjectionKind.Property && p.Member.Name == "Port");

        Assert.DoesNotContain(descriptor.InjectionPoints, p => p.Member.Name == "ReadOnly");
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InjectionTargetNotWritable);
    }

    [Fact]
    public void Bean方法产出独立描述并解开Task()
    {
        var result = Scan();

        var manual = result.Components.Single(
            d => d.Source == RegistrationSource.BeanMethod && d.DisplayName == "manual");
        Assert.Equal(typeof(IClock), manual.ImplementationType);
        Assert.Equal(5, manual.Order);
        Assert.Equal(typeof(SampleConfiguration), manual.FactoryDeclaringType);

        var async = result.Components.Single(
            d => d.Source == RegistrationSource.BeanMethod && d.DisplayName == "AsyncClock");
        Assert.Equal(typeof(IClock), async.ImplementationType);
        Assert.Equal(BeanLifetime.Prototype, async.Lifetime);
    }

    [Fact]
    public void 返回void的Bean方法产生错误诊断()
    {
        var result = Scan();

        Assert.Contains(result.Diagnostics, d => d.Level == SharpBootDiagnosticLevel.Error);
    }

    [Fact]
    public void Import引入无组件注解的类型()
    {
        var result = Scan();

        var imported = Find(result, typeof(ImportedService));
        Assert.Equal(RegistrationSource.Import, imported.Source);
        Assert.Contains(ServiceKey.Of<ImportedService>(), imported.Services);
    }

    [Fact]
    public void ImportSelector可按条件产出类型()
    {
        var result = Scan();

        Assert.Equal(1, result.Components.Count(d => d.ImplementationType == typeof(ImportedService)));
    }

    [Fact]
    public void 注册顺序先按Order再按元数据()
    {
        var result = Scan();
        var orders = result.Components.Select(d => d.Order).ToArray();

        Assert.Equal(orders.OrderBy(o => o).ToArray(), orders);
        Assert.True(
            result.Components.FindIndex(d => d.ImplementationType == typeof(EarlyComponent))
            < result.Components.FindIndex(d => d.ImplementationType == typeof(LateComponent)));
    }

    [Fact]
    public void 重复Bean名称产生诊断()
    {
        var result = Scan();

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateBeanName);
    }

    [Fact]
    public void Profile不匹配时跳过注册()
    {
        var skipped = Scan();
        Assert.DoesNotContain(skipped.Components, d => d.ImplementationType == typeof(ProdOnlyService));
        Assert.Contains(skipped.Diagnostics, d => d.Code == DiagnosticCodes.ConditionNotMatched);

        var active = Scan("prod");
        Assert.Contains(active.Components, d => d.ImplementationType == typeof(ProdOnlyService));
    }

    [Fact]
    public void 切面描述按分组匹配通知方法()
    {
        var descriptor = Find(Scan(), typeof(SampleAspect));

        var aspect = Assert.IsType<AspectDescriptor>(descriptor.Aspect);
        var pointcut = Assert.Single(aspect.Pointcuts);
        Assert.Equal(1, aspect.Order);
        Assert.Equal(2, pointcut.Order);
        Assert.NotNull(pointcut.Before);
        Assert.NotNull(pointcut.Around);
        Assert.Null(pointcut.After);
    }

    [Fact]
    public void 描述文本包含生命周期与服务()
    {
        var text = Find(Scan(), typeof(OrderRepository)).ToString();

        Assert.Contains("Scoped", text, StringComparison.Ordinal);
        Assert.Contains(nameof(IClock), text, StringComparison.Ordinal);
    }
}

/// <summary>
/// 列表查找辅助。
/// </summary>
internal static class ListExtensions
{
    internal static int FindIndex<T>(this IReadOnlyList<T> list, Func<T, bool> predicate)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (predicate(list[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
