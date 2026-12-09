using SharpBoot.Abstractions;
using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>
/// 模板求值：混合文本、单一表达式、嵌套花括号与位置报错。
/// </summary>
public sealed class ExpressionTemplateTests
{
    private static readonly ExpressionTemplateEvaluator Evaluator =
        new(new DefaultExpressionEngine());

    private static TemplateResult Eval(string text, object? root = null)
        => Evaluator.Evaluate(text, new ExpressionContext(root));

    [Fact]
    public void 没有表达式标记时原样返回()
    {
        var result = Eval("plain text");

        Assert.Equal("plain text", result.Value);
        Assert.True(result.IsSingleExpression);
    }

    [Fact]
    public void 单一表达式保留原始类型()
    {
        var result = Eval("#{2 + 3}");

        Assert.Equal(5, result.Value);
        Assert.IsType<int>(result.Value);
        Assert.True(result.IsSingleExpression);
    }

    [Fact]
    public void 单一表达式返回布尔与对象()
    {
        Assert.Equal(true, Eval("#{1 < 2}").Value);
        Assert.True(Eval("#{'x'}").Value is string);
    }

    [Fact]
    public void 混合文本拼接为字符串()
    {
        var result = Eval("n=#{2 + 3}");

        Assert.Equal("n=5", result.Value);
        Assert.False(result.IsSingleExpression);
    }

    [Fact]
    public void 多个表达式拼接()
    {
        Assert.Equal("ab", Eval("#{'a'}#{'b'}").Value);
        Assert.Equal("1-2", Eval("#{1}-#{2}").Value);
    }

    [Fact]
    public void 表达式在字符串任意位置()
    {
        Assert.Equal("x1y", Eval("x#{1}y").Value);
        Assert.Equal("1xy", Eval("#{1}xy").Value);
        Assert.Equal("xy1", Eval("xy#{1}").Value);
    }

    [Fact]
    public void null结果拼接为空串()
    {
        Assert.Equal("v=", Eval("v=#{null}").Value);
    }

    [Fact]
    public void 嵌套花括号按深度匹配()
    {
        // 外层是模板标记，内层是内联字典：必须写成 #{#{...}}，
        // 只写一层会被当成「模板里含变量引用」。
        var result = Eval("#{#{'a': 1}}");

        Assert.IsType<Dictionary<object, object?>>(result.Value);
        Assert.True(result.IsSingleExpression);
    }

    [Fact]
    public void 字符串里的花括号不参与配对()
    {
        var result = Eval("#{'{'}");

        Assert.Equal("{", result.Value);
    }

    [Fact]
    public void 未闭合标记报错并带位置()
    {
        // 模板层的错误包装成 ExpressionEvaluationException，
        // 内部是 ExpressionSyntaxException（保留位置信息）。
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("abc #{1 + 2"));

        Assert.Contains("未闭合", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 表达式错误被包装并带位置()
    {
        var error = Assert.Throws<ExpressionEvaluationException>(() => Eval("x#{1 +}y"));

        Assert.Contains("求值失败", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 根对象可用于模板()
    {
        var root = new TemplateRoot { Name = "demo" };

        Assert.Equal("hello demo", Eval("hello #{Name}", root).Value);
    }

    [Fact]
    public void ContainsExpression判断标记()
    {
        Assert.True(ExpressionTemplate.ContainsExpression("#{1}"));
        Assert.False(ExpressionTemplate.ContainsExpression("plain"));
        Assert.False(ExpressionTemplate.ContainsExpression("#name"));
    }

    [Fact]
    public void UnwrapSingle只剥单个表达式()
    {
        Assert.Equal("1 + 2", ExpressionTemplate.UnwrapSingle("#{1 + 2}"));
        Assert.Null(ExpressionTemplate.UnwrapSingle("#{1} #{2}"));
        Assert.Null(ExpressionTemplate.UnwrapSingle("plain"));
        Assert.Null(ExpressionTemplate.UnwrapSingle("#{1"));
    }

    [Fact]
    public void Split返回字面与表达式片段()
    {
        var segments = ExpressionTemplate.Split("a#{1}b");

        Assert.Equal(3, segments.Count);
        Assert.False(segments[0].IsExpression);
        Assert.True(segments[1].IsExpression);
        Assert.Equal("1", segments[1].Text);
        Assert.False(segments[2].IsExpression);
    }

    /// <summary>模板求值用的根对象。</summary>
    public sealed class TemplateRoot
    {
        /// <summary>名称。</summary>
        public string Name { get; set; } = string.Empty;
    }
}

/// <summary>
/// 安全策略：类型白名单、静态调用开关、构造开关、长度与深度限制。
/// </summary>
public sealed class ExpressionSecurityTests
{
    [Fact]
    public void 默认禁止静态调用不在白名单里的类型()
    {
        var engine = new DefaultExpressionEngine();

        // Math 在白名单里，可直接用。
        Assert.Equal(2, engine.Evaluate("Math.Max(1, 2)", ExpressionContext.Empty));

        // System.IO 不在白名单里，即使 AllowStaticCall 默认放开也会被拒。
        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("System.IO.File.Exists('x')", ExpressionContext.Empty));

        Assert.Contains("安全策略", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 关闭静态调用后连白名单类型也不可用()
    {
        var options = new ExpressionOptions { AllowStaticCall = false };
        var engine = new DefaultExpressionEngine(options);

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("Math.Max(1, 2)", ExpressionContext.Empty));

        Assert.Contains("AllowStaticCall", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 显式允许命名空间后可访问其下类型()
    {
        var options = new ExpressionOptions { AllowStaticCall = true }
            .AllowType("SharpBoot.Tests.Expressions.SecurityProbe");

        var engine = new DefaultExpressionEngine(options);

        Assert.Equal("ok", engine.Evaluate("T(SharpBoot.Tests.Expressions.SecurityProbe).Ping()", ExpressionContext.Empty));
    }

    [Fact]
    public void 显式禁止的成员不可调用()
    {
        var options = new ExpressionOptions { AllowStaticCall = true }
            .AllowType("SharpBoot.Tests.Expressions.SecurityProbe")
            .DenyMember("SharpBoot.Tests.Expressions.SecurityProbe.Danger");

        var engine = new DefaultExpressionEngine(options);

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("T(SharpBoot.Tests.Expressions.SecurityProbe).Danger()", ExpressionContext.Empty));

        Assert.Contains("显式禁止", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 默认禁止构造不在白名单里的类型()
    {
        var engine = new DefaultExpressionEngine();

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("new System.IO.FileInfo('x')", ExpressionContext.Empty));

        Assert.Contains("安全策略", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 白名单类型可以构造()
    {
        var engine = new DefaultExpressionEngine();

        Assert.IsType<System.Text.StringBuilder>(
            engine.Evaluate("new System.Text.StringBuilder()", ExpressionContext.Empty));
    }

    [Fact]
    public void 关闭构造后明确拒绝()
    {
        var options = new ExpressionOptions { AllowConstruction = false };
        var engine = new DefaultExpressionEngine(options);

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("new System.Text.StringBuilder()", ExpressionContext.Empty));

        Assert.Contains("AllowConstruction", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 超长表达式被拒绝()
    {
        var options = new ExpressionOptions { MaxLength = 10 };
        var engine = new DefaultExpressionEngine(options);

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("1 + 2 + 3 + 4 + 5", ExpressionContext.Empty));

        Assert.Contains("长度", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 嵌套过深被拒绝()
    {
        var options = new ExpressionOptions { MaxDepth = 3 };
        var engine = new DefaultExpressionEngine(options);

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("((((1))))", ExpressionContext.Empty));

        Assert.Contains("深度", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 关闭Bean引用后明确拒绝()
    {
        var options = new ExpressionOptions { AllowBeanReference = false };
        var engine = new DefaultExpressionEngine(options);
        var context = new ExpressionContext(container: new StubContainer());

        var error = Assert.Throws<ExpressionEvaluationException>(
            () => engine.Evaluate("@service", context));

        Assert.Contains("Bean 引用", error.Message, StringComparison.Ordinal);
    }

    /// <summary>最简容器实现，用于验证 Bean 引用路径。</summary>
    private sealed class StubContainer : IContainer
    {
        public object Resolve(ServiceKey key) => throw new NotSupportedException();

        public object? ResolveOptional(ServiceKey key) => null;

        public object? ResolveOptionalByName(string name) => null;

        public IReadOnlyList<object> ResolveAll(Type serviceType) => [];

        public IReadOnlyDictionary<string, object> ResolveAllNamed(Type serviceType)
            => new Dictionary<string, object>();

        public bool IsRegistered(ServiceKey key) => false;

        public int CountRegistrations(Type serviceType) => 0;

        public IServiceScope CreateScope() => throw new NotSupportedException();

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>安全测试用的探针类型，必须是顶层 public 才能被 TypeResolver 按全名找到。</summary>
public static class SecurityProbe
{
    /// <summary>安全方法。</summary>
    /// <returns>固定值。</returns>
    public static string Ping() => "ok";

    /// <summary>被显式禁止的方法。</summary>
    /// <returns>永远不会被调用。</returns>
    public static string Danger() => "danger";
}
