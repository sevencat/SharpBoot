namespace SharpBoot.Expressions;

/// <summary>
/// 词法单元种类。
/// </summary>
public enum TokenKind
{
    /// <summary>输入结束。</summary>
    End = 0,

    /// <summary>标识符或关键字。</summary>
    Identifier,

    /// <summary>字符串字面量（已解转义）。</summary>
    String,

    /// <summary>整数或浮点字面量（已解析为对应 CLR 数值）。</summary>
    Number,

    /// <summary><c>true</c>。</summary>
    True,

    /// <summary><c>false</c>。</summary>
    False,

    /// <summary><c>null</c>。</summary>
    Null,

    /// <summary><c>+</c>。</summary>
    Plus,

    /// <summary><c>-</c>。</summary>
    Minus,

    /// <summary><c>*</c>。</summary>
    Star,

    /// <summary><c>/</c>。</summary>
    Slash,

    /// <summary><c>%</c>。</summary>
    Percent,

    /// <summary><c>^</c>（幂）。</summary>
    Caret,

    /// <summary><c>!</c>。</summary>
    Bang,

    /// <summary><c>==</c>。</summary>
    EqualEqual,

    /// <summary><c>!=</c>。</summary>
    BangEqual,

    /// <summary><c>&lt;</c>。</summary>
    Less,

    /// <summary><c>&lt;=</c>。</summary>
    LessEqual,

    /// <summary><c>&gt;</c>。</summary>
    Greater,

    /// <summary><c>&gt;=</c>。</summary>
    GreaterEqual,

    /// <summary><c>&amp;&amp;</c>。</summary>
    AmpAmp,

    /// <summary><c>||</c>。</summary>
    PipePipe,

    /// <summary><c>=</c>（赋值）。</summary>
    Assign,

    /// <summary><c>?</c>（三元）。</summary>
    Question,

    /// <summary><c>:</c>（三元分支分隔，也用于内联字典）。</summary>
    Colon,

    /// <summary><c>.</c>。</summary>
    Dot,

    /// <summary><c>,</c>。</summary>
    Comma,

    /// <summary><c>;</c>（表达式列表分隔）。</summary>
    Semicolon,

    /// <summary><c>(</c>。</summary>
    LeftParen,

    /// <summary><c>)</c>。</summary>
    RightParen,

    /// <summary><c>[</c>。</summary>
    LeftBracket,

    /// <summary><c>]</c>。</summary>
    RightBracket,

    /// <summary><c>{</c>。</summary>
    LeftBrace,

    /// <summary><c>}</c>。</summary>
    RightBrace,

    /// <summary><c>#{</c>：内联字典字面量的起始。</summary>
    HashBrace,

    /// <summary><c>#</c> 后跟名字：变量引用。</summary>
    Variable,

    /// <summary><c>$</c>：与 <c>{</c> 组合成「最后一个匹配」运算符 <c>.${...}</c>。</summary>
    Dollar,

    /// <summary><c>@</c> 后跟名字：容器 Bean 引用。</summary>
    At,
}

/// <summary>
/// 一个词法单元。
/// </summary>
/// <param name="Kind">种类。</param>
/// <param name="Text">原始文本（字符串为解转义后的值）。</param>
/// <param name="Value">数值或字符串字面量的已解析值；其它种类为 <see langword="null"/>。</param>
/// <param name="Position">在表达式中的起始字符下标（从 0 开始）。</param>
/// <param name="Length">原始长度。</param>
public readonly record struct Token(TokenKind Kind, string Text, object? Value, int Position, int Length)
{
    /// <summary>返回便于诊断的文本。</summary>
    /// <returns>形如 <c>Identifier('name') @3</c> 的文本。</returns>
    public override string ToString() => $"{Kind}('{Text}') @{Position}";
}
