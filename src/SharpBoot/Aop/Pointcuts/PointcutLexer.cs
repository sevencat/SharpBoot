using System.Text;

namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 切入点表达式的词法单元种类。
/// </summary>
public enum PointcutTokenKind
{
    /// <summary>输入结束。</summary>
    End = 0,

    /// <summary>标识符，可能是指示符名、类型名或方法名。</summary>
    Identifier,

    /// <summary><c>*</c>：单段任意字符。</summary>
    Star,

    /// <summary><c>..</c>：任意层级或任意参数。</summary>
    DoubleDot,

    /// <summary><c>+</c>：子类型。</summary>
    Plus,

    /// <summary><c>.</c>。</summary>
    Dot,

    /// <summary><c>(</c>。</summary>
    LeftParen,

    /// <summary><c>)</c>。</summary>
    RightParen,

    /// <summary><c>,</c>。</summary>
    Comma,

    /// <summary><c>&amp;&amp;</c> 或 <c>and</c>。</summary>
    And,

    /// <summary><c>||</c> 或 <c>or</c>。</summary>
    Or,

    /// <summary><c>!</c> 或 <c>not</c>。</summary>
    Not,

    /// <summary><c>@</c>：注解指示符前缀。</summary>
    At,

    /// <summary>冒号，用于 <c>bean(name)</c> 之外的扩展语法保留。</summary>
    Colon,
}

/// <summary>
/// 切入点词法单元。
/// </summary>
/// <param name="Kind">种类。</param>
/// <param name="Text">原始文本。</param>
/// <param name="Position">起始下标。</param>
/// <param name="PrecededBySpace">
/// 该记号之前是否出现过空白。语法层用它区分「空白分隔的两个模式」
/// （<c>execution(* Submit(..))</c> 的返回类型与方法名）与「点号连接的一整段」
/// （<c>My.Ns.Service</c>）——词法层丢弃空白后，仅凭记号无法区分两者。
/// </param>
public readonly record struct PointcutToken(
    PointcutTokenKind Kind,
    string Text,
    int Position,
    bool PrecededBySpace = false)
{
    /// <summary>返回便于诊断的文本。</summary>
    /// <returns>形如 <c>Identifier('execution') @0</c> 的文本。</returns>
    public override string ToString() => $"{Kind}('{Text}') @{Position}";
}

/// <summary>
/// 切入点表达式的词法分析器。
/// </summary>
/// <remarks>
/// 只认识 AspectJ 语法需要的记号：标识符（含 <c>*</c> 通配段与 <c>..</c>）、括号、逗号、
/// 逻辑运算符、<c>@</c> 前缀与 <c>+</c> 子类型标记。
/// </remarks>
public static class PointcutLexer
{
    /// <summary>切分表达式。</summary>
    /// <param name="text">表达式文本。</param>
    /// <returns>词法单元序列，最后一项为 <see cref="PointcutTokenKind.End"/>。</returns>
    /// <exception cref="PointcutSyntaxException">遇到无法识别的字符。</exception>
    public static IReadOnlyList<PointcutToken> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var tokens = new List<PointcutToken>();
        var index = 0;
        var sawSpace = false;

        while (index < text.Length)
        {
            var ch = text[index];

            if (char.IsWhiteSpace(ch))
            {
                sawSpace = true;
                index++;
                continue;
            }

            var start = index;

            switch (ch)
            {
                case '*':
                    tokens.Add(new PointcutToken(PointcutTokenKind.Star, "*", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case '.':
                    if (index + 1 < text.Length && text[index + 1] == '.')
                    {
                        tokens.Add(new PointcutToken(PointcutTokenKind.DoubleDot, "..", start, sawSpace));
                        index += 2;
                    }
                    else
                    {
                        tokens.Add(new PointcutToken(PointcutTokenKind.Dot, ".", start, sawSpace));
                        index++;
                    }

                    sawSpace = false;
                    continue;

                case '+':
                    tokens.Add(new PointcutToken(PointcutTokenKind.Plus, "+", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case '(':
                    tokens.Add(new PointcutToken(PointcutTokenKind.LeftParen, "(", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case ')':
                    tokens.Add(new PointcutToken(PointcutTokenKind.RightParen, ")", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case ',':
                    tokens.Add(new PointcutToken(PointcutTokenKind.Comma, ",", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case ':':
                    tokens.Add(new PointcutToken(PointcutTokenKind.Colon, ":", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case '@':
                    tokens.Add(new PointcutToken(PointcutTokenKind.At, "@", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case '&' when index + 1 < text.Length && text[index + 1] == '&':
                    tokens.Add(new PointcutToken(PointcutTokenKind.And, "&&", start, sawSpace));
                    index += 2;
                    sawSpace = false;
                    continue;

                case '|' when index + 1 < text.Length && text[index + 1] == '|':
                    tokens.Add(new PointcutToken(PointcutTokenKind.Or, "||", start, sawSpace));
                    index += 2;
                    sawSpace = false;
                    continue;

                case '!' when !(index + 1 < text.Length && text[index + 1] == '='):
                    tokens.Add(new PointcutToken(PointcutTokenKind.Not, "!", start, sawSpace));
                    index++;
                    sawSpace = false;
                    continue;

                case '&':
                    throw new PointcutSyntaxException(text, start, "单个 '&' 不是合法运算符，请用 '&&' 或 'and'");

                case '|':
                    throw new PointcutSyntaxException(text, start, "单个 '|' 不是合法运算符，请用 '||' 或 'or'");

                default:
                    break;
            }

            if (IsIdentifierStart(ch))
            {
                index++;
                while (index < text.Length && IsIdentifierPart(text[index]))
                {
                    index++;
                }

                var word = text[start..index];
                var kind = word switch
                {
                    "and" => PointcutTokenKind.And,
                    "or" => PointcutTokenKind.Or,
                    "not" => PointcutTokenKind.Not,
                    _ => PointcutTokenKind.Identifier,
                };

                tokens.Add(new PointcutToken(kind, word, start, sawSpace));
                sawSpace = false;
                continue;
            }

            throw new PointcutSyntaxException(text, start, $"无法识别的字符 '{ch}'");
        }

        tokens.Add(new PointcutToken(PointcutTokenKind.End, string.Empty, text.Length, sawSpace));
        return tokens;
    }

    private static bool IsIdentifierStart(char ch)
        => char.IsLetter(ch) || ch == '_' || ch == '$';

    private static bool IsIdentifierPart(char ch)
        => char.IsLetterOrDigit(ch) || ch == '_' || ch == '$';
}
