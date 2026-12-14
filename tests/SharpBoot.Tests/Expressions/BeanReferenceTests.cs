using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Containers;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>被 <c>@bean</c> 引用的组件。</summary>
[Component("orderService")]
public sealed class OrderServiceForExpression
{
    /// <summary>服务名。</summary>
    public string Name => "order-service";
}

/// <summary>
/// <c>@bean</c> 引用与容器联动的验证。
/// </summary>
public sealed class BeanReferenceTests
{
    private const string SampleNamespace = "SharpBoot.Tests.Expressions";

    private static (IContainer Container, ExpressionContext Context) Build()
    {
        var app = new SharpBootBuilder()
            .Scan(typeof(BeanReferenceTests).Assembly, SampleNamespace)
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .UseBackend(activator => new SharpBootContainerBackend(activator))
            .Build();

        var context = new ExpressionContext(container: app.Container);
        return (app.Container, context);
    }

    [Fact]
    public void 按名称引用Bean()
    {
        var (container, context) = Build();
        using var _ = container;

        var engine = new DefaultExpressionEngine();
        var bean = engine.Evaluate("@orderService", context);

        Assert.IsType<OrderServiceForExpression>(bean);
    }

    [Fact]
    public void 按类型引用Bean()
    {
        var (container, context) = Build();
        using var _ = container;

        var engine = new DefaultExpressionEngine();
        var bean = engine.Evaluate("@(SharpBoot.Tests.Expressions.OrderServiceForExpression)", context);

        Assert.IsType<OrderServiceForExpression>(bean);
    }

    [Fact]
    public void 可继续在Bean上取成员()
    {
        var (container, context) = Build();
        using var _ = container;

        var engine = new DefaultExpressionEngine();
        Assert.Equal("order-service", engine.Evaluate("@orderService.Name", context));
    }

    [Fact]
    public void 找不到Bean时给出名字()
    {
        var (container, context) = Build();
        using var _ = container;

        var engine = new DefaultExpressionEngine();
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("@missingBean", context));

        Assert.Contains("missingBean", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 没有容器时明确报错()
    {
        var engine = new DefaultExpressionEngine();
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("@orderService", ExpressionContext.Empty));

        Assert.Contains("容器", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 模板中可用Bean引用()
    {
        var (container, context) = Build();
        using var _ = container;

        var evaluator = new ExpressionTemplateEvaluator(new DefaultExpressionEngine());
        var result = evaluator.Evaluate("name=#{@orderService.Name}", context);

        Assert.Equal("name=order-service", result.Value);
        Assert.False(result.IsSingleExpression);
    }
}
