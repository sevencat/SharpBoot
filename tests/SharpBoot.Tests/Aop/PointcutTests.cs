using System.Reflection;
using SharpBoot.Aop.Pointcuts;

namespace SharpBoot.Tests.Aop.Samples;

/// <summary>方法级标记特性。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AuditedAttribute : Attribute
{
}

/// <summary>类型级标记特性。</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class TransactionalAttribute : Attribute
{
}

/// <summary>被切面匹配的服务接口。</summary>
public interface IPointcutService
{
    /// <summary>提交。</summary>
    void Submit(int amount);

    /// <summary>查询。</summary>
    string Get(int id);

    /// <summary>无参。</summary>
    void Ping();
}

/// <summary>带标记的实现。</summary>
[Transactional]
public sealed class PointcutService : IPointcutService
{
    /// <inheritdoc />
    [Audited]
    public void Submit(int amount)
    {
    }

    /// <inheritdoc />
    public string Get(int id) => "x";

    /// <inheritdoc />
    public void Ping()
    {
    }
}

/// <summary>不带标记的实现。</summary>
public sealed class PlainPointcutService : IPointcutService
{
    /// <inheritdoc />
    public void Submit(int amount)
    {
    }

    /// <inheritdoc />
    public string Get(int id) => "y";

    /// <inheritdoc />
    public void Ping()
    {
    }
}

/// <summary>同名的另一个服务，用于验证 namespace 限定。</summary>
public sealed class OrderServiceProbe
{
    /// <summary>方法。</summary>
    public void Run()
    {
    }
}

/// <summary>
/// 切入点解析与匹配。
/// </summary>
public sealed class PointcutTests
{
    private static PointcutTarget Target<T>(
        string methodName,
        Type? declaringType = null,
        string? beanName = null)
    {
        var type = declaringType ?? typeof(T);
        var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{type.Name} 上没有 {methodName}");

        return new PointcutTarget(method, type, type, beanName);
    }

    private static bool Match(string expression, PointcutTarget target)
        => PointcutMatcher.Create(expression).Matches(target);

    [Fact]
    public void execution按方法名通配匹配()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("execution(* Submit(..))", target));
        Assert.True(Match("execution(* Sub*(..))", target));
        Assert.True(Match("execution(* *(..))", target));
        Assert.False(Match("execution(* Get(..))", target));
    }

    [Fact]
    public void execution按返回类型限定()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));
        var get = Target<PointcutService>(nameof(PointcutService.Get));

        Assert.True(Match("execution(String Get(..))", get));
        Assert.False(Match("execution(String Submit(..))", submit));
    }

    [Fact]
    public void execution按参数个数与类型()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));
        var ping = Target<PointcutService>(nameof(PointcutService.Ping));

        Assert.True(Match("execution(* Submit(Int32))", submit));
        Assert.False(Match("execution(* Submit())", submit));
        Assert.True(Match("execution(* Ping())", ping));
        Assert.False(Match("execution(* Ping(Int32))", ping));
    }

    [Fact]
    public void execution的点点匹配任意参数()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));
        var ping = Target<PointcutService>(nameof(PointcutService.Ping));

        Assert.True(Match("execution(* *(..))", submit));
        Assert.True(Match("execution(* *(..))", ping));
    }

    [Fact]
    public void execution可限定声明类型()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("execution(* PointcutService.Submit(..))", target));
        Assert.True(Match("execution(* *PointcutService.Submit(..))", target));
        Assert.False(Match("execution(* PlainPointcutService.Submit(..))", target));
    }

    [Fact]
    public void within按类型名匹配()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("within(PointcutService)", target));
        Assert.True(Match("within(*Service)", target));
        Assert.False(Match("within(*Dao)", target));
    }

    [Fact]
    public void annotation匹配方法上的特性()
    {
        var audited = Target<PointcutService>(nameof(PointcutService.Submit));
        var plain = Target<PointcutService>(nameof(PointcutService.Get));

        Assert.True(Match("@annotation(AuditedAttribute)", audited));
        Assert.False(Match("@annotation(AuditedAttribute)", plain));
    }

    [Fact]
    public void annotation支持通配与短名()
    {
        var audited = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("@annotation(Audited)", audited));
        Assert.True(Match("@annotation(*Audited*)", audited));
    }

    [Fact]
    public void within注解匹配类型上的特性()
    {
        var marked = Target<PointcutService>(nameof(PointcutService.Get));
        var plain = Target<PlainPointcutService>(nameof(PlainPointcutService.Get));

        Assert.True(Match("@within(TransactionalAttribute)", marked));
        Assert.False(Match("@within(TransactionalAttribute)", plain));
    }

    [Fact]
    public void target注解检查继承链()
    {
        var marked = Target<PointcutService>(nameof(PointcutService.Get));

        Assert.True(Match("@target(TransactionalAttribute)", marked));
    }

    [Fact]
    public void args按参数类型匹配()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));
        var ping = Target<PointcutService>(nameof(PointcutService.Ping));

        Assert.True(Match("args(Int32)", submit));
        Assert.True(Match("args(..)", ping));
        Assert.False(Match("args(String)", submit));
    }

    [Fact]
    public void bean按名称匹配()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit), beanName: "orderService");

        Assert.True(Match("bean(orderService)", target));
        Assert.True(Match("bean(order*)", target));
        Assert.False(Match("bean(other)", target));
    }

    [Fact]
    public void bean在名称未知时不匹配()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.False(Match("bean(orderService)", target));
    }

    [Fact]
    public void 逻辑与或非与括号()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("within(PointcutService) && execution(* Submit(..))", submit));
        Assert.False(Match("within(PointcutService) && execution(* Get(..))", submit));
        Assert.True(Match("within(*Dao) || execution(* Submit(..))", submit));
        Assert.True(Match("!within(*Dao)", submit));

        // 括号改变优先级：a || (b && c) 与 (a || b) && c 不同。
        Assert.True(Match(
            "execution(* Get(..)) || (within(PointcutService) && execution(* Submit(..)))",
            submit));
    }

    [Fact]
    public void and与or关键字等价于符号()
    {
        var submit = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("within(PointcutService) and execution(* Submit(..))", submit));
        Assert.True(Match("within(*Dao) or execution(* Submit(..))", submit));
        Assert.True(Match("not within(*Dao)", submit));
    }

    [Fact]
    public void true恒为真()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        Assert.True(Match("true()", target));
    }

    [Fact]
    public void 不支持的指示符报错()
    {
        var error = Assert.Throws<PointcutSyntaxException>(
            () => PointcutParser.Parse("unknown(*)"));

        Assert.Contains("不支持的指示符", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, error.Position);
    }

    [Fact]
    public void 缺少右括号报错()
    {
        var error = Assert.Throws<PointcutSyntaxException>(
            () => PointcutParser.Parse("execution(* Submit(..)"));

        Assert.Contains("缺少 ')'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 单个与号报错并提示()
    {
        var error = Assert.Throws<PointcutSyntaxException>(
            () => PointcutParser.Parse("within(A) & within(B)"));

        Assert.Contains("&&", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryParse不抛异常()
    {
        Assert.True(PointcutParser.TryParse("execution(* *(..))", out var node, out _));
        Assert.NotNull(node);

        Assert.False(PointcutParser.TryParse("execution(", out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void 子类型标记匹配派生类型()
    {
        var target = Target<PointcutService>(nameof(PointcutService.Submit));

        // PointcutService 不是 IPointcutService 的实例匹配方向判断：
        // `+` 表示「该类型或其子类型」，因此用具体类型匹配自身成立。
        Assert.True(Match("within(SharpBoot.Tests.Aop.Samples.PointcutService+)", target));
    }

    [Fact]
    public void 解析结果可用于复用()
    {
        var matcher = PointcutMatcher.Create("within(*Service) && execution(* *(..))");

        for (var i = 0; i < 50; i++)
        {
            Assert.True(matcher.Matches(Target<PointcutService>(nameof(PointcutService.Get))));
        }
    }
}
