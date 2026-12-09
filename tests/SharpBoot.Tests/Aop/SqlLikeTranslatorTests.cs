using SharpBoot.Aop.Pointcuts;

namespace SharpBoot.Tests.Aop;

/// <summary>
/// SQL-Like 属性写法到切入点表达式的翻译。
/// </summary>
public sealed class SqlLikeTranslatorTests
{
    [Fact]
    public void 全限定翻译为execution()
    {
        var expression = SqlLikePointcutTranslator.Translate(
            nameSpace: "My.App",
            className: "*Service",
            methodName: "Get*",
            returnType: "*");

        Assert.Equal("execution(* My.App.*Service.Get*(..))", expression);
    }

    [Fact]
    public void 只有类名时不限定命名空间()
    {
        var expression = SqlLikePointcutTranslator.Translate(className: "OrderService");

        Assert.Equal("execution(* OrderService.*(..))", expression);
    }

    [Fact]
    public void 全空时退化为恒真()
    {
        Assert.Equal("true()", SqlLikePointcutTranslator.Translate());
    }

    [Fact]
    public void 追加注解条件()
    {
        var expression = SqlLikePointcutTranslator.Translate(
            className: "*Service",
            methodName: "Submit",
            attributeType: "Audited");

        Assert.Equal("execution(* *Service.Submit(..)) && @annotation(Audited)", expression);
    }

    [Fact]
    public void SQL通配被归一为星号()
    {
        var expression = SqlLikePointcutTranslator.Translate(className: "%Service", methodName: "Get_");

        Assert.Equal("execution(* *Service.Get*(..))", expression);
    }

    [Fact]
    public void 翻译结果可被解析()
    {
        var expression = SqlLikePointcutTranslator.Translate(
            nameSpace: "SharpBoot.Tests.Aop.Samples",
            className: "*Service",
            methodName: "*");

        var matcher = PointcutMatcher.Create(expression);
        var type = typeof(Samples.PointcutService);
        var method = type.GetMethod(nameof(Samples.PointcutService.Get))!;

        Assert.True(matcher.Matches(
            new PointcutTarget(method, type, type)));
    }
}
