using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>求值用的根对象。</summary>
public sealed class SampleRoot
{
    /// <summary>名称。</summary>
    public string Name { get; set; } = "demo";

    /// <summary>数量。</summary>
    public int Count { get; set; } = 3;

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>可空金额。</summary>
    public decimal? Amount { get; set; }

    /// <summary>标签。</summary>
    public List<string> Tags { get; set; } = ["a", "b"];

    /// <summary>公开字段。</summary>
    public string Code = "C1";
}

/// <summary>
/// 运算符求值：算术、关系、逻辑、三元、赋值、表达式列表与数值提升。
/// </summary>
public sealed class ExpressionOperatorsTests
{
    private static readonly DefaultExpressionEngine Engine = new();

    private static object? Eval(string expression, object? root = null, IDictionary<string, object?>? variables = null)
        => Engine.Evaluate(expression, new ExpressionContext(root, container: null, variables));

    [Theory]
    [InlineData("1 + 2", 3)]
    [InlineData("10 - 4", 6)]
    [InlineData("3 * 4", 12)]
    [InlineData("10 / 4", 2)]
    [InlineData("10 % 3", 1)]
    [InlineData("2 + 3 * 4", 14)]
    [InlineData("(2 + 3) * 4", 20)]
    public void 整数算术遵循优先级与整除(string source, int expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Fact]
    public void 混合类型按提升规则计算()
    {
        Assert.Equal(3L, Eval("1 + 2L"));
        Assert.IsType<long>(Eval("1 + 2L"));

        Assert.Equal(3.5, Eval("1 + 2.5"));
        Assert.IsType<double>(Eval("1 + 2.5"));

        // decimal 优先于 double：避免精度意外降级。
        Assert.IsType<decimal>(Eval("2m + 1"));
        Assert.Equal(3m, Eval("2m + 1"));
    }

    [Fact]
    public void 幂运算返回double且右结合()
    {
        Assert.Equal(9.0, Eval("3 ^ 2"));
        Assert.Equal(512.0, Eval("2 ^ 3 ^ 2"));
    }

    [Fact]
    public void 一元负号先于幂运算()
    {
        // SpEL 文档示例：-2 ^ 4 == 16，即 (-2)^4 而不是 -(2^4)。
        Assert.Equal(16.0, Eval("-2 ^ 4"));
    }

    [Fact]
    public void 除数为零给明确错误()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("1 / 0"));

        Assert.Contains("除数为零", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("'a' + 'b'", "ab")]
    [InlineData("'n=' + 1", "n=1")]
    [InlineData("1 + 'x'", "1x")]
    public void 字符串拼接(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Fact]
    public void 日期与时间跨度运算()
    {
        var holder = new DateTimeHolder();

        Assert.Equal(TimeSpan.FromDays(2), Eval("D2 - D1", holder));
        Assert.Equal(new DateTime(2020, 1, 3), Eval("D1 + (D2 - D1)", holder));
    }

    [Theory]
    [InlineData("1 < 2", true)]
    [InlineData("2 <= 2", true)]
    [InlineData("3 > 4", false)]
    [InlineData("4 >= 4", true)]
    [InlineData("'a' < 'b'", true)]
    public void 关系比较(string source, bool expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("1 == 1", true)]
    [InlineData("1 == 1.0", true)]
    [InlineData("1 != 2", true)]
    [InlineData("'a' == 'a'", true)]
    [InlineData("'a' == 'A'", false)]
    [InlineData("null == null", true)]
    [InlineData("1 == null", false)]
    public void 相等判断(string source, bool expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("true and false", false)]
    [InlineData("true && true", true)]
    [InlineData("false or true", true)]
    [InlineData("false || false", false)]
    [InlineData("true xor true", false)]
    [InlineData("true xor false", true)]
    [InlineData("not true", false)]
    [InlineData("!false", true)]
    public void 逻辑运算(string source, bool expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Fact]
    public void 逻辑运算短路()
    {
        var variables = new MutableBag { ["hit"] = false };

        // 右侧会赋值；短路时不应执行。
        _ = Eval("false and (#hit = true)", variables: variables);

        Assert.Equal(false, variables["hit"]);
    }

    [Fact]
    public void 非布尔参与逻辑运算时报错()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("1 and true"));

        Assert.Contains("布尔", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("true ? 1 : 2", 1)]
    [InlineData("false ? 1 : 2", 2)]
    public void 三元运算(string source, int expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Fact]
    public void 嵌套三元右结合()
    {
        Assert.Equal("b", Eval("false ? 'a' : true ? 'b' : 'c'"));
    }

    [Fact]
    public void 变量读取与赋值()
    {
        var variables = new MutableBag { ["n"] = 1 };

        Assert.Equal(1, Eval("#n", variables: variables));

        _ = Eval("#n = 5", variables: variables);
        Assert.Equal(5, variables["n"]);
    }

    [Fact]
    public void 表达式列表返回最后一个值()
    {
        var variables = new MutableBag { ["a"] = 0 };

        var result = Eval("(#a = 1; #a = #a + 1; #a)", variables: variables);

        Assert.Equal(2, result);
    }

    [Fact]
    public void 根对象属性与字段可裸名访问()
    {
        var root = new SampleRoot { Name = "order", Count = 7, Amount = 12.5m };

        Assert.Equal("order", Eval("Name", root));
        Assert.Equal(7, Eval("Count", root));
        Assert.Equal(12.5m, Eval("Amount", root));
        Assert.Equal("C1", Eval("Code", root));
    }

    [Fact]
    public void 根对象为空时裸名访问报错()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Name"));

        Assert.Contains("根对象", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 不存在的属性报错并给出类型名()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Missing", new SampleRoot()));

        Assert.Contains(nameof(SampleRoot), error.Message, StringComparison.Ordinal);
        Assert.Contains("Missing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void in运算判断集合与字符串包含()
    {
        var variables = new MutableBag { ["list"] = new List<int> { 1, 2, 3 } };

        Assert.Equal(true, Eval("2 in #list", variables: variables));
        Assert.Equal(false, Eval("9 in #list", variables: variables));
        Assert.Equal(true, Eval("'ell' in 'hello'"));
    }

    [Fact]
    public void like按SQL通配匹配()
    {
        Assert.True((bool)Eval("'OrderService' like '*Service'")!);
        Assert.True((bool)Eval("'OrderService' like '%Service'")!);
        Assert.True((bool)Eval("'OrderService' like 'Order_ervice'")!);
        Assert.False((bool)Eval("'OrderDao' like '*Service'")!);
    }

    [Fact]
    public void matches按正则匹配()
    {
        Assert.True((bool)Eval("'abc123' matches '^[a-z]+[0-9]+$'")!);
        Assert.False((bool)Eval("'abc' matches '^[0-9]+$'")!);
    }

    [Fact]
    public void 语法错误带位置()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Eval("1 + "));

        Assert.True(error.Position >= 0);
    }

    [Fact]
    public void TryEvaluate不抛异常()
    {
        Assert.False(Engine.TryEvaluate("1 +", ExpressionContext.Empty, out _));
        Assert.True(Engine.TryEvaluate("1 + 1", ExpressionContext.Empty, out var value));
        Assert.Equal(2, value);
    }

    /// <summary>日期运算用的根对象。</summary>
    public sealed class DateTimeHolder
    {
        /// <summary>较早日期。</summary>
        public DateTime D1 { get; } = new(2020, 1, 1);

        /// <summary>较晚日期。</summary>
        public DateTime D2 { get; } = new(2020, 1, 3);
    }

    /// <summary>可写变量集合。</summary>
    private sealed class MutableBag : Dictionary<string, object?>
    {
        public MutableBag()
            : base(StringComparer.Ordinal)
        {
        }
    }
}
