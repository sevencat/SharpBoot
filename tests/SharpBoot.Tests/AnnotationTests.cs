using Microsoft.Extensions.Configuration;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Tests.Attributes;

/// <summary>
/// 锁定注解语义：默认值、继承关系与条件判断行为。
/// </summary>
public sealed class AnnotationTests
{
    [Fact]
    public void 派生组件注解都继承自Component且不改语义()
    {
        Assert.True(typeof(ServiceAttribute).IsSubclassOf(typeof(ComponentAttribute)));
        Assert.True(typeof(RepositoryAttribute).IsSubclassOf(typeof(ComponentAttribute)));
        Assert.True(typeof(ControllerAttribute).IsSubclassOf(typeof(ComponentAttribute)));
        Assert.True(typeof(RestControllerAttribute).IsSubclassOf(typeof(ControllerAttribute)));
        Assert.True(typeof(ConfigurationAttribute).IsSubclassOf(typeof(ComponentAttribute)));
    }

    [Fact]
    public void 组件注解默认生命周期为Singleton()
    {
        Assert.Equal(BeanLifetime.Singleton, new ComponentAttribute().Lifetime);
        Assert.Equal(BeanLifetime.Singleton, new ServiceAttribute().Lifetime);
        Assert.Equal(BeanLifetime.Singleton, new BeanAttribute().Lifetime);
    }

    [Fact]
    public void 组件注解可从类继承()
    {
        var usage = typeof(ComponentAttribute).GetCustomAttributes(typeof(AttributeUsageAttribute), inherit: false)
            .Cast<AttributeUsageAttribute>()
            .Single();

        Assert.True(usage.Inherited);
        Assert.False(usage.AllowMultiple);
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
    }

    [Fact]
    public void DependsOn支持按类型与按名称两种声明()
    {
        var byName = new DependsOnAttribute("a", "b");
        Assert.Equal(new[] { "a", "b" }, byName.Names);
        Assert.Empty(byName.Types);

        var byType = new DependsOnAttribute(typeof(IContainer), typeof(IServiceScope));
        Assert.Equal(new[] { typeof(IContainer), typeof(IServiceScope) }, byType.Types);
        Assert.Empty(byType.Names);
    }

    [Fact]
    public void Value默认不忽略解析失败且环境变量为Fallback()
    {
        var value = new ValueAttribute("${app.name}");

        Assert.Equal("${app.name}", value.Text);
        Assert.False(value.IgnoreUnresolvablePlaceholders);
        Assert.Null(value.DefaultValue);
        Assert.Equal(EnvironmentVariableMode.Fallback, value.EnvironmentVariableMode);
    }

    [Fact]
    public void Autowired默认必填()
    {
        Assert.True(new AutowiredAttribute().Required);
        Assert.False(new AutowiredAttribute(false).Required);
    }

    [Fact]
    public void Pointcut允许多个而Advice不允许多个()
    {
        var pointcut = typeof(PointcutAttribute).GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>()
            .Single();
        var before = typeof(BeforeAttribute).GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>()
            .Single();

        Assert.True(pointcut.AllowMultiple);
        Assert.False(before.AllowMultiple);
    }
}

/// <summary>
/// 条件装配的判定语义，用可控上下文逐条验证。
/// </summary>
public sealed class ConditionalTests
{
    [Fact]
    public void OnBean在存在注册时成立()
    {
        var context = new FakeConditionContext();
        context.Registry.Register(ServiceKey.Of<IContainer>());

        Assert.True(new ConditionalOnBeanAttribute { Types = [typeof(IContainer)] }.Matches(context));
        Assert.False(new ConditionalOnBeanAttribute { Types = [typeof(IServiceScope)] }.Matches(context));
    }

    [Fact]
    public void OnMissingBean在无注册时成立()
    {
        var context = new FakeConditionContext();

        Assert.True(new ConditionalOnMissingBeanAttribute { Types = [typeof(IContainer)] }.Matches(context));

        context.Registry.Register(ServiceKey.Of<IContainer>());
        Assert.False(new ConditionalOnMissingBeanAttribute { Types = [typeof(IContainer)] }.Matches(context));
    }

    [Fact]
    public void OnBean支持按名称匹配()
    {
        var context = new FakeConditionContext();
        context.Registry.Register(ServiceKey.Of<IContainer>("main"));

        Assert.True(new ConditionalOnBeanAttribute { Keys = [ServiceKey.Of<IContainer>("main")] }.Matches(context));
        Assert.False(new ConditionalOnBeanAttribute { Keys = [ServiceKey.Of<IContainer>("other")] }.Matches(context));
    }

    [Fact]
    public void OnClass按可加载性判定()
    {
        var context = new FakeConditionContext();
        context.Types[typeof(IContainer).FullName!] = typeof(IContainer);

        Assert.True(new ConditionalOnClassAttribute { TypeNames = [typeof(IContainer).FullName!] }.Matches(context));
        Assert.False(new ConditionalOnClassAttribute { TypeNames = ["No.Such.Type"] }.Matches(context));
        Assert.True(new ConditionalOnMissingClassAttribute { TypeNames = ["No.Such.Type"] }.Matches(context));
        Assert.False(new ConditionalOnMissingClassAttribute { TypeNames = [typeof(IContainer).FullName!] }.Matches(context));
    }

    [Fact]
    public void OnProperty按键存在性_期望值与MatchIfMissing判定()
    {
        var context = new FakeConditionContext(new Dictionary<string, string?>
        {
            ["feature.enabled"] = "true",
            ["feature.name"] = "demo",
        });

        Assert.True(new ConditionalOnPropertyAttribute("feature.enabled") { HavingValue = "true" }.Matches(context));
        Assert.True(new ConditionalOnPropertyAttribute("feature.enabled") { HavingValue = "TRUE" }.Matches(context));
        Assert.False(new ConditionalOnPropertyAttribute("feature.enabled") { HavingValue = "false" }.Matches(context));
        Assert.True(new ConditionalOnPropertyAttribute("feature.name").Matches(context));
        Assert.False(new ConditionalOnPropertyAttribute("feature.absent").Matches(context));
        Assert.True(new ConditionalOnPropertyAttribute("feature.absent") { MatchIfMissing = true }.Matches(context));
    }

    [Fact]
    public void OnExpression把求值失败视为不成立()
    {
        var context = new FakeConditionContext();
        context.ExpressionResult = true;
        Assert.True(new ConditionalOnExpressionAttribute("1 == 1").Matches(context));

        context.ExpressionResult = false;
        Assert.False(new ConditionalOnExpressionAttribute("1 == 2").Matches(context));
    }

    [Fact]
    public void Profile注解支持取反()
    {
        var normal = new ProfileAttribute("dev", "test");
        Assert.Equal(new[] { "dev", "test" }, normal.Profiles);
        Assert.False(normal.Negate);

        var negated = new ProfileAttribute("prod") { Negate = true };
        Assert.True(negated.Negate);
    }

    private sealed class FakeConditionRegistry : IBeanRegistry
    {
        private readonly List<ServiceKey> _keys = [];

        public void Register(ServiceKey key) => _keys.Add(key);

        public bool IsRegistered(ServiceKey key) => _keys.Contains(key);

        public int CountRegistrations(Type serviceType)
            => _keys.Count(key => key.ServiceType == serviceType && key.Name is null);
    }

    private sealed class FakeConditionContext : IConditionContext
    {
        public FakeConditionContext(Dictionary<string, string?>? values = null)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            Configuration = config;
        }

        public FakeConditionRegistry Registry { get; } = new();

        IBeanRegistry IConditionContext.Registry => Registry;

        public Dictionary<string, Type> Types { get; } = new(StringComparer.Ordinal);

        public IConfiguration Configuration { get; }

        public IReadOnlyCollection<string> ActiveProfiles { get; } = [];

        public bool ExpressionResult { get; set; }

        public Type? FindType(string fullName)
            => Types.TryGetValue(fullName, out var type) ? type : null;

        public bool EvaluateExpression(string expression) => ExpressionResult;
    }
}
