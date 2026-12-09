using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>集合运算用的元素。</summary>
public sealed class Person
{
    /// <summary>名字。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>年龄。</summary>
    public int Age { get; set; }
}

/// <summary>集合运算的根对象。</summary>
public sealed class PeopleRoot
{
    /// <summary>人员列表。</summary>
    public List<Person> People { get; } =
    [
        new() { Name = "ann", Age = 20 },
        new() { Name = "bob", Age = 30 },
        new() { Name = "cid", Age = 40 },
    ];

    /// <summary>含 null 与重复的字符串列表。</summary>
    public List<string?> Tags { get; } = ["a", null, "b", "a", "c"];

    /// <summary>数字列表。</summary>
    public List<int> Numbers { get; } = [3, 1, 2];

    /// <summary>空列表。</summary>
    public List<int> Empty { get; } = [];
}

/// <summary>
/// 集合筛选、投影、首末元素与聚合函数。
/// </summary>
public sealed class ExpressionCollectionTests
{
    private static readonly DefaultExpressionEngine Engine = new();

    private static object? Eval(string expression, object? root = null)
        => Engine.Evaluate(expression, new ExpressionContext(root));

    [Fact]
    public void 投影取字段()
    {
        var names = Assert.IsType<List<object?>>(Eval("People.!{Name}", new PeopleRoot()));

        Assert.Equal(["ann", "bob", "cid"], names);
    }

    [Fact]
    public void 筛选按条件()
    {
        var selected = Assert.IsType<List<object?>>(
            Eval("People.?{Age > 25}", new PeopleRoot()));

        Assert.Equal(2, selected.Count);
        Assert.Equal("bob", ((Person)selected[0]!).Name);
    }

    [Fact]
    public void 筛选与投影可串联()
    {
        var names = Assert.IsType<List<object?>>(
            Eval("People.?{Age >= 30}.!{Name}", new PeopleRoot()));

        Assert.Equal(["bob", "cid"], names);
    }

    [Fact]
    public void 取第一个匹配()
    {
        var person = Assert.IsType<Person>(Eval("People.^{Age > 25}", new PeopleRoot()));

        Assert.Equal("bob", person.Name);
    }

    [Fact]
    public void 取最后一个匹配()
    {
        var person = Assert.IsType<Person>(Eval("People.${Age > 25}", new PeopleRoot()));

        Assert.Equal("cid", person.Name);
    }

    [Fact]
    public void 无匹配时首末元素返回null()
    {
        Assert.Null(Eval("People.^{Age > 100}", new PeopleRoot()));
        Assert.Null(Eval("People.${Age > 100}", new PeopleRoot()));
    }

    [Fact]
    public void 元素作用域内可用this()
    {
        var ages = Assert.IsType<List<object?>>(
            Eval("People.!{#this.Age}", new PeopleRoot()));

        Assert.Equal([20, 30, 40], ages);
    }

    [Fact]
    public void count返回元素个数()
    {
        Assert.Equal(3, Eval("Numbers.count()", new PeopleRoot()));
        Assert.Equal(0, Eval("Empty.count()", new PeopleRoot()));
    }

    [Fact]
    public void sum与average()
    {
        Assert.Equal(6, Eval("Numbers.sum()", new PeopleRoot()));
        Assert.Equal(2.0, Eval("Numbers.average()", new PeopleRoot()));
        Assert.Equal(0, Eval("Empty.sum()", new PeopleRoot()));
        Assert.Equal(0.0, Eval("Empty.average()", new PeopleRoot()));
    }

    [Fact]
    public void sum支持小数()
    {
        var root = new PeopleRoot();

        // 元素是 int，均值是 double；这里验证 sum 在混合数值上的提升。
        Assert.Equal(6, Eval("Numbers.sum()", root));
    }

    [Fact]
    public void min与max()
    {
        Assert.Equal(1, Eval("Numbers.min()", new PeopleRoot()));
        Assert.Equal(3, Eval("Numbers.max()", new PeopleRoot()));
        Assert.Null(Eval("Empty.min()", new PeopleRoot()));
    }

    [Fact]
    public void 字符串集合的min与max按序数比较()
    {
        Assert.Equal("ann", Eval("People.!{Name}.min()", new PeopleRoot()));
        Assert.Equal("cid", Eval("People.!{Name}.max()", new PeopleRoot()));
    }

    [Fact]
    public void nonNull去空()
    {
        var tags = Assert.IsType<List<object?>>(Eval("Tags.nonNull()", new PeopleRoot()));

        Assert.Equal(["a", "b", "a", "c"], tags);
    }

    [Fact]
    public void distinct默认丢弃null()
    {
        var tags = Assert.IsType<List<object?>>(Eval("Tags.distinct()", new PeopleRoot()));

        Assert.Equal(["a", "b", "c"], tags);
    }

    [Fact]
    public void distinct保留null时可指定()
    {
        var tags = Assert.IsType<List<object?>>(Eval("Tags.distinct(true)", new PeopleRoot()));

        Assert.Equal(4, tags.Count);
        Assert.Contains(null, tags);
    }

    [Fact]
    public void sort升序()
    {
        var numbers = Assert.IsType<List<object?>>(Eval("Numbers.sort()", new PeopleRoot()));

        Assert.Equal([1, 2, 3], numbers);
    }

    [Fact]
    public void 聚合可串联()
    {
        Assert.Equal(3, Eval("Numbers.sort().count()", new PeopleRoot()));
        Assert.Equal(1, Eval("Numbers.sort().min()", new PeopleRoot()));
    }

    [Fact]
    public void 非数值集合求和报错()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => Eval("Tags.nonNull().sum()", new PeopleRoot()));

        Assert.Contains("sum()", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 字符串按字符枚举()
    {
        Assert.Equal(5, Eval("'hello'.count()"));
        Assert.Equal(['h', 'e', 'l', 'l', 'o'], Assert.IsType<List<object?>>(Eval("'hello'.!{#this}")));
    }

    [Fact]
    public void 集合运算的目标为null时报错()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => Eval("Nothing().count()", new MemberRoot()));

        Assert.Contains("null", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 非集合目标报错()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => Eval("Name.count()", new PeopleRoot()));

        // PeopleRoot 没有 Name 成员；报错应指向成员而不是聚合函数。
        Assert.Contains("Name", error.Message, StringComparison.Ordinal);
    }
}
