using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>成员访问与方法调用的根对象。</summary>
public sealed class MemberRoot
{
    /// <summary>名称。</summary>
    public string Name { get; set; } = "root";

    /// <summary>嵌套对象。</summary>
    public NestedPart Nested { get; } = new();

    /// <summary>数字列表。</summary>
    public List<int> Numbers { get; } = [10, 20, 30];

    /// <summary>字符串字典。</summary>
    public Dictionary<string, string> Map { get; } = new(StringComparer.Ordinal)
    {
        ["a"] = "alpha",
    };

    /// <summary>方法：拼接。</summary>
    /// <param name="suffix">后缀。</param>
    /// <returns>拼接结果。</returns>
    public string Join(string suffix) => Name + suffix;

    /// <summary>方法重载：一个 int 参数。</summary>
    /// <param name="value">值。</param>
    /// <returns>文字说明。</returns>
    public string Pick(int value) => $"int:{value}";

    /// <summary>方法重载：一个 string 参数。</summary>
    /// <param name="value">值。</param>
    /// <returns>文字说明。</returns>
    public string Pick(string value) => $"string:{value}";

    /// <summary>会抛异常的方法。</summary>
    public void Explode() => throw new InvalidOperationException("inner");

    /// <summary>返回 null 的方法，用于验证链式访问的明确报错。</summary>
    /// <returns><see langword="null"/>。</returns>
    public NestedPart? Nothing() => null;
}

/// <summary>嵌套对象。</summary>
public sealed class NestedPart
{
    /// <summary>值。</summary>
    public int Value { get; set; } = 42;

    /// <summary>更深一层。</summary>
    public NestedPart? Deeper { get; set; }
}

/// <summary>
/// 成员访问、索引、方法调用、类型引用、构造与内联集合。
/// </summary>
public sealed class ExpressionMemberTests
{
    private static readonly DefaultExpressionEngine Engine = new();

    private static object? Eval(string expression, object? root = null)
        => Engine.Evaluate(expression, new ExpressionContext(root));

    [Fact]
    public void 属性链按顺序取值()
    {
        var root = new MemberRoot();
        root.Nested.Deeper = new NestedPart { Value = 99 };

        Assert.Equal("root", Eval("Name", root));
        Assert.Equal(42, Eval("Nested.Value", root));
        Assert.Equal(99, Eval("Nested.Deeper.Value", root));
    }

    [Fact]
    public void 成员名忽略大小写()
    {
        var root = new MemberRoot();

        Assert.Equal("root", Eval("name", root));
        Assert.Equal(42, Eval("NESTED.value", root));
    }

    [Fact]
    public void 数组与列表按下标访问()
    {
        var root = new MemberRoot();

        Assert.Equal(10, Eval("Numbers[0]", root));
        Assert.Equal(30, Eval("Numbers[2]", root));
    }

    [Fact]
    public void 字典按键访问()
    {
        var root = new MemberRoot();

        Assert.Equal("alpha", Eval("Map['a']", root));
    }

    [Fact]
    public void 字符串按下标取字符()
    {
        Assert.Equal('e', Eval("'hello'[1]"));
    }

    [Fact]
    public void 索引越界给明确错误()
    {
        var root = new MemberRoot();

        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Numbers[5]", root));

        Assert.Contains("超出", error.Message, StringComparison.Ordinal);
        Assert.Contains("范围", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 访问null目标给明确错误()
    {
        var root = new MemberRoot();

        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Nothing().Value", root));

        Assert.Contains("null", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 实例方法调用()
    {
        var root = new MemberRoot();

        Assert.Equal("root!", Eval("Join('!')", root));
    }

    [Fact]
    public void 重载按实参类型选择()
    {
        var root = new MemberRoot();

        Assert.Equal("int:7", Eval("Pick(7)", root));
        Assert.Equal("string:x", Eval("Pick('x')", root));
    }

    [Fact]
    public void 方法抛出的异常被剥开并带位置()
    {
        var root = new MemberRoot();

        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Explode()", root));

        Assert.Contains("inner", error.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    [Fact]
    public void 静态方法通过类型名调用()
    {
        Assert.Equal("abc", Eval("System.String.Concat('ab','c')"));
        Assert.Equal(4, Eval("System.Math.Max(3, 4)"));
    }

    [Fact]
    public void 静态方法用短类型名调用()
    {
        Assert.Equal(4, Eval("Math.Max(3, 4)"));
    }

    [Fact]
    public void T类型引用()
    {
        Assert.Equal(typeof(DateTime), Eval("T(System.DateTime)"));
        Assert.Equal(typeof(string), Eval("T(String)"));
    }

    [Fact]
    public void new构造对象()
    {
        var text = Eval("new System.Text.StringBuilder('ab').ToString()");

        Assert.Equal("ab", text);
        Assert.IsType<DateTime>(Eval("new System.DateTime(2020, 1, 2)"));
    }

    [Fact]
    public void new构造失败时给出类型名()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => Eval("new System.DateTime(1, 2)"));

        Assert.Contains("构造器", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 内联列表()
    {
        var list = Assert.IsType<List<object?>>(Eval("{1, 2, 3}"));

        Assert.Equal([1, 2, 3], list);
    }

    [Fact]
    public void 空内联列表()
    {
        var list = Assert.IsType<List<object?>>(Eval("{}"));

        Assert.Empty(list);
    }

    [Fact]
    public void 内联字典()
    {
        var map = Assert.IsType<Dictionary<object, object?>>(Eval("#{'a': 1, 'b': 2}"));

        Assert.Equal(1, map["a"]);
        Assert.Equal(2, map["b"]);
    }

    [Fact]
    public void 内联集合可作为in的右操作数()
    {
        Assert.True((bool)Eval("2 in {1, 2, 3}")!);
        Assert.False((bool)Eval("9 in {1, 2, 3}")!);
    }

    [Fact]
    public void 找不到方法时列出参数个数()
    {
        var root = new MemberRoot();

        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("Join(1, 2, 3)", root));

        Assert.Contains("3", error.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(MemberRoot.Join), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 找不到类型时报错并给出类型名()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("T(No.Such.Type)"));

        Assert.Contains("No.Such.Type", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 成员与方法混合链()
    {
        var root = new MemberRoot();

        // Join('-') 返回 "root-"，拼上 Name 得到 "root-root"。
        Assert.Equal("root-root", Eval("Join('-') + Name", root));
        Assert.Equal(2, Eval("Nested.Value - 40", root));
    }

    [Fact]
    public void 反射成员查找被缓存()
    {
        var root = new MemberRoot();

        // 反复求值不应报错，也不应因缓存失效而变慢；这里只断言结果稳定。
        for (var i = 0; i < 100; i++)
        {
            Assert.Equal("root", Eval("Name", root));
        }
    }
}
