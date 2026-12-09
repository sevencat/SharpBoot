using SharpBoot.Expressions;

namespace SharpBoot.Tests.Expressions;

/// <summary>
/// 词法分析：字面量解析、转义、位置信息与错误定位。
/// </summary>
public sealed class ExpressionLexerTests
{
    private static IReadOnlyList<Token> Lex(string text) => ExpressionLexer.Tokenize(text);

    private static IReadOnlyList<TokenKind> Kinds(string text)
        => Lex(text).Select(static token => token.Kind).ToArray();

    /// <summary>去掉结尾的 <see cref="TokenKind.End"/>，便于断言表达式主体。</summary>
    private static IReadOnlyList<TokenKind> BodyKinds(string text)
        => Lex(text).Select(static token => token.Kind).SkipLast(1).ToArray();

    [Fact]
    public void 空表达式产生单个结束标记()
    {
        var tokens = Lex(string.Empty);

        Assert.Single(tokens);
        Assert.Equal(TokenKind.End, tokens[0].Kind);
    }

    [Theory]
    [InlineData("''", "")]
    [InlineData("'abc'", "abc")]
    [InlineData("'Tony''s Pizza'", "Tony's Pizza")]
    [InlineData("'a''''b'", "a''b")]
    public void 单引号字符串与双写转义(string source, string expected)
    {
        var token = Lex(source)[0];

        Assert.Equal(TokenKind.String, token.Kind);
        Assert.Equal(expected, token.Value);
    }

    [Fact]
    public void 未闭合字符串报错并带位置()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Lex("'abc"));

        Assert.Equal("'abc", error.Expression);
        Assert.Equal(0, error.Position);
        Assert.Contains("未闭合", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("42", 42)]
    [InlineData("0", 0)]
    [InlineData("2147483647", int.MaxValue)]
    public void 十进制整数(string source, int expected)
    {
        var token = Lex(source)[0];

        Assert.Equal(TokenKind.Number, token.Kind);
        Assert.Equal(expected, token.Value);
    }

    [Fact]
    public void 负号是独立的一元运算符()
    {
        // 符号不属于字面量：语法层用一元运算处理，词法层只产出数字。
        var tokens = Lex("-1");

        Assert.Equal(TokenKind.Minus, tokens[0].Kind);
        Assert.Equal(TokenKind.Number, tokens[1].Kind);
        Assert.Equal(1, tokens[1].Value);
    }

    [Fact]
    public void 超出int范围的整数用long()
    {
        var token = Lex("9000000000")[0];

        Assert.IsType<long>(token.Value);
        Assert.Equal(9_000_000_000L, token.Value);
    }

    [Fact]
    public void 十六进制整数()
    {
        var token = Lex("0x7FFFFFFF")[0];

        Assert.Equal(TokenKind.Number, token.Kind);
        Assert.Equal(int.MaxValue, token.Value);
    }

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData("6.0221415E+23", 6.0221415E+23)]
    [InlineData("1e4", 1e4)]
    public void 浮点字面量(string source, double expected)
    {
        var token = Lex(source)[0];

        Assert.Equal(TokenKind.Number, token.Kind);
        Assert.Equal(expected, token.Value);
    }

    [Fact]
    public void 小数后缀产生decimal()
    {
        var token = Lex("1000.00m")[0];

        Assert.IsType<decimal>(token.Value);
        Assert.Equal(1000.00m, token.Value);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void 布尔字面量(string source, bool expected)
    {
        var token = Lex(source)[0];

        Assert.Equal(expected, token.Value);
    }

    [Fact]
    public void null字面量()
    {
        var token = Lex("null")[0];

        Assert.Equal(TokenKind.Null, token.Kind);
        Assert.Null(token.Value);
    }

    [Fact]
    public void 关键字保持为标识符由语法层识别()
    {
        var tokens = Lex("and or not new in like between is matches");

        Assert.All(
            tokens.Take(9),
            static token => Assert.Equal(TokenKind.Identifier, token.Kind));
    }

    [Fact]
    public void 变量引用()
    {
        var root = Lex("#root")[0];
        var custom = Lex("#this")[0];

        Assert.Equal(TokenKind.Variable, root.Kind);
        Assert.Equal("root", root.Text);
        Assert.Equal("this", custom.Text);
    }

    [Fact]
    public void 井号后缺少变量名报错()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Lex("# "));

        Assert.Contains("变量名", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 内联字典起始标记()
    {
        var tokens = Lex("#{'a':1}");

        Assert.Equal(TokenKind.HashBrace, tokens[0].Kind);
        Assert.Equal(TokenKind.String, tokens[1].Kind);
    }

    [Fact]
    public void 双字符运算符()
    {
        Assert.Equal(
            [
                TokenKind.EqualEqual,
                TokenKind.BangEqual,
                TokenKind.LessEqual,
                TokenKind.GreaterEqual,
                TokenKind.AmpAmp,
                TokenKind.PipePipe,
            ],
            BodyKinds("== != <= >= && ||"));
    }

    [Fact]
    public void 单字符运算符与括号()
    {
        Assert.Equal(
            [
                TokenKind.Plus,
                TokenKind.Minus,
                TokenKind.Star,
                TokenKind.Slash,
                TokenKind.Percent,
                TokenKind.Caret,
                TokenKind.Bang,
                TokenKind.Assign,
                TokenKind.Question,
                TokenKind.Colon,
                TokenKind.LeftParen,
                TokenKind.RightParen,
                TokenKind.LeftBracket,
                TokenKind.RightBracket,
                TokenKind.LeftBrace,
                TokenKind.RightBrace,
                TokenKind.Comma,
                TokenKind.Semicolon,
                TokenKind.End,
            ],
            Kinds("+ - * / % ^ ! = ? : ( ) [ ] { } , ;"));    }

    [Fact]
    public void 单个与号报错并提示写法()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Lex("a & b"));

        Assert.Contains("and", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 单个竖线报错并提示写法()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Lex("a | b"));

        Assert.Contains("or", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 无法识别的字符报错并带位置()
    {
        var error = Assert.Throws<ExpressionSyntaxException>(() => Lex("a ` b"));

        Assert.Equal(2, error.Position);
        Assert.Contains("`", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 位置信息指向原始字符下标()
    {
        var tokens = Lex("1 + 22");

        Assert.Equal(0, tokens[0].Position);
        Assert.Equal(2, tokens[1].Position);
        Assert.Equal(4, tokens[2].Position);
        Assert.Equal(6, tokens[3].Position);
    }

    [Fact]
    public void 成员访问的点与小数点的区分()
    {
        var property = Lex("a.b");
        Assert.Equal(TokenKind.Dot, property[1].Kind);

        var number = Lex("a.5");
        // a 后面紧跟 .5 会被识别为小数；这是刻意的：SpEL 里属性访问必须点后跟标识符。
        Assert.Equal(TokenKind.Number, number[1].Kind);
        Assert.Equal(0.5, number[1].Value);
    }

    [Fact]
    public void 空白被完全忽略()
    {
        Assert.Equal(
            [TokenKind.Number, TokenKind.Plus, TokenKind.Number, TokenKind.End],
            Kinds("  1   +   2  "));
    }
}
