using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Metadata;
using SharpBoot.Scanning;
using SharpBoot.Tests.Scanning.Samples;

namespace SharpBoot.Tests.Scanning;

/// <summary>
/// 组合注解、JSR 风格注入标记、配置声明收集与注册器登记。
/// </summary>
public sealed class ExtendedAnnotationTests
{
    private static ScanResult Scan()
        => ComponentScanner.Scan(new ScanOptions
        {
            Assemblies = [typeof(ExtendedAnnotationTests).Assembly],
            NamespacePrefixes = ["SharpBoot.Tests.Scanning.Samples"],
        });

    private static ComponentDescriptor Find(ScanResult result, Type implementationType)
        => result.Components.Single(d => d.ImplementationType == implementationType
            && d.Source != RegistrationSource.BeanMethod);

    [Fact]
    public void 组合注解通过AliasFor映射Bean名称()
    {
        var descriptor = Find(Scan(), typeof(AliasAnnotatedService));

        Assert.Contains(ServiceKey.Of<AliasAnnotatedService>("aliasService"), descriptor.Services);
        Assert.Equal("aliasService", descriptor.DisplayName);
    }

    [Fact]
    public void 注解类本身不会被注册为组件()
    {
        var result = Scan();

        Assert.DoesNotContain(result.Components, d => d.ImplementationType == typeof(MyServiceAttribute));
    }

    [Fact]
    public void Inject标记的属性被识别为注入点()
    {
        var descriptor = Find(Scan(), typeof(JsrStyleSample));

        var injected = Assert.Single(descriptor.InjectionPoints,
            p => p.Member.Name == nameof(JsrStyleSample.Injected));
        Assert.True(injected.Required);
        Assert.Null(injected.Qualifier);
    }

    [Fact]
    public void Resource显式名称被识别()
    {
        var descriptor = Find(Scan(), typeof(JsrStyleSample));

        var named = Assert.Single(descriptor.InjectionPoints,
            p => p.Member.Name == nameof(JsrStyleSample.Named));
        Assert.Equal("orderRepo", named.Qualifier);
    }

    [Fact]
    public void NamedAttribute等价于Qualifier()
    {
        var descriptor = Find(Scan(), typeof(JsrStyleSample));

        var byAttribute = Assert.Single(descriptor.InjectionPoints,
            p => p.Member.Name == nameof(JsrStyleSample.NamedByAttribute));
        Assert.Equal("orderRepo", byAttribute.Qualifier);
    }

    [Fact]
    public void Resource的属性形式可给出名称与可选性()
    {
        var descriptor = Find(Scan(), typeof(JsrStyleSample));

        var optional = Assert.Single(descriptor.InjectionPoints,
            p => p.Member.Name == nameof(JsrStyleSample.Optional));
        Assert.Equal("explicitName", optional.Qualifier);
        Assert.False(optional.Required);
    }

    [Fact]
    public void EnableConfigurationProperties被收集()
    {
        var result = Scan();

        Assert.Contains(typeof(StorageOptions), result.ConfigurationPropertyTypes);
    }

    [Fact]
    public void ConfigurationPropertiesScan的命名空间被收集()
    {
        var result = Scan();

        Assert.Contains("SharpBoot.Tests.Scanning.Samples.Options", result.ConfigurationPropertyNamespaces);
    }

    [Fact]
    public void Import注册器被记为待执行而不是立即实例化()
    {
        var result = Scan();

        var pending = Assert.Single(result.Registrars, r => r.RegistrarType == typeof(SampleRegistrar));
        Assert.Equal(typeof(RegistrarHost), pending.ImportingType);
        Assert.Equal(0, SampleRegistrar.Invocations);
    }

    [Fact]
    public void OnSingleCandidate按注册数量判断()
    {
        var registry = new CountingRegistry();
        var context = new SingleCandidateContext(registry);

        Assert.False(new ConditionalOnSingleCandidateAttribute(typeof(IClock)).Matches(context));

        registry.Count = 1;
        Assert.True(new ConditionalOnSingleCandidateAttribute(typeof(IClock)).Matches(context));

        registry.Count = 2;
        Assert.False(new ConditionalOnSingleCandidateAttribute(typeof(IClock)).Matches(context));
    }

    private sealed class CountingRegistry : IBeanRegistry
    {
        public int Count { get; set; }

        public bool IsRegistered(ServiceKey key) => Count > 0;

        public int CountRegistrations(Type serviceType) => Count;
    }

    private sealed class SingleCandidateContext : IConditionContext
    {
        public SingleCandidateContext(IBeanRegistry registry)
        {
            Registry = registry;
            Configuration = new ConfigurationBuilder().Build();
        }

        public IBeanRegistry Registry { get; }

        public IConfiguration Configuration { get; }

        public IReadOnlyCollection<string> ActiveProfiles { get; } = [];

        public Type? FindType(string fullName) => null;

        public bool EvaluateExpression(string expression) => false;
    }
}

/// <summary>
/// 占位符解析器：递归替换、默认值、类型转换与错误定位。
/// </summary>
public sealed class PlaceholderPropertyResolverTests
{
    private static PlaceholderPropertyResolver CreateResolver(params (string Key, string? Value)[] pairs)
    {
        var values = pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new PlaceholderPropertyResolver(configuration);
    }

    [Fact]
    public void 单个占位符返回强类型值()
    {
        var resolver = CreateResolver(("app.port", "8080"));

        Assert.Equal(8080, resolver.Resolve("${app.port}", typeof(int), "Port"));
    }

    [Fact]
    public void 支持默认值语法()
    {
        var resolver = CreateResolver();

        Assert.Equal("fallback", resolver.Resolve("${missing:fallback}", typeof(string), "Name"));
        Assert.Equal(42, resolver.Resolve("${missing:42}", typeof(int), "Port"));
    }

    [Fact]
    public void 混合文本按字符串拼接()
    {
        var resolver = CreateResolver(("app.name", "demo"), ("app.port", "8080"));

        Assert.Equal("demo:8080", resolver.Resolve("${app.name}:${app.port}", typeof(string), "Uri"));
    }

    [Fact]
    public void 递归解析嵌套占位符()
    {
        var resolver = CreateResolver(("a", "${b}"), ("b", "deep"));

        Assert.Equal("deep", resolver.Resolve("${a}", typeof(string), "Chain"));
    }

    [Fact]
    public void 循环引用被检测()
    {
        var resolver = CreateResolver(("a", "${b}"), ("b", "${a}"));

        Assert.Throws<InjectionException>(() => resolver.Resolve("${a}", typeof(string), "Loop"));
    }

    [Fact]
    public void 缺少键且无默认值时抛异常()
    {
        var resolver = CreateResolver();

        Assert.Throws<InjectionException>(() => resolver.Resolve("${missing}", typeof(string), "Missing"));
        Assert.False(resolver.TryResolve("${missing}", typeof(string), out _));
    }

    [Fact]
    public void 支持基元枚举与集合转换()
    {
        var resolver = CreateResolver(
            ("flag", "true"),
            ("level", "warn"),
            ("ports", "1,2,3"),
            ("span", "00:01:30"));

        Assert.Equal(true, resolver.Resolve("${flag}", typeof(bool), "Flag"));
        Assert.Equal(LogLevel.Warn, resolver.Resolve("${level}", typeof(LogLevel), "Level"));
        Assert.Equal(new[] { 1, 2, 3 }, resolver.Resolve("${ports}", typeof(int[]), "Ports"));

        var list = Assert.IsType<List<int>>(resolver.Resolve("${ports}", typeof(List<int>), "Ports"));
        Assert.Equal(new[] { 1, 2, 3 }, list);
        Assert.Equal(TimeSpan.FromSeconds(90), resolver.Resolve("${span}", typeof(TimeSpan), "Span"));
    }

    [Fact]
    public void 转换失败时消息包含成员与配置键()
    {
        var resolver = CreateResolver(("app.port", "not-a-number"));

        var error = Assert.Throws<InjectionException>(
            () => resolver.Resolve("${app.port}", typeof(int), "Sample.Port"));

        Assert.Contains("Sample.Port", error.Message, StringComparison.Ordinal);
        Assert.Contains("app.port", error.Message, StringComparison.Ordinal);
    }

    private enum LogLevel
    {
        Info,
        Warn,
    }
}
