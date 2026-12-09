using System.Globalization;
using System.Text;

namespace SharpBoot.Expressions;

/// <summary>
/// SpEL 词法分析器。
/// </summary>
/// <remarks>
/// <para>
/// 支持的字面量：单引号字符串（<c>''</c> 转义单引号）、十进制/十六进制整数、
/// 带小数与指数以及 <c>d/m/f</c> 后缀的浮点、<c>true</c>/<c>false</c>/<c>null</c>。
/// </para>
/// <para>
/// 关键字以标识符形式产出，由语法分析器按文本识别（<c>and</c>/<c>or</c>/<c>not</c>/
/// <c>in</c>/<c>like</c>/<c>between</c>/<c>is</c>/<c>matches</c>/<c>new</c>）。
/// 这样新增关键字不需要改词法层。
/// </para>
/// <para>
/// 所有错误都带字符位置，因为表达式通常写在注解里，报错必须能指到具体位置。
/// </para>
/// </remarks>
public sealed class ExpressionLexer
{
    private readonly string _text;
    private int _position;

    private ExpressionLexer(string text)
    {
        _text = text;
    }

    /// <summary>把表达式文本切分为词法单元。</summary>
    /// <param name="text">表达式文本。</param>
    /// <returns>词法单元序列，最后一项必为 <see cref="TokenKind.End"/>。</returns>
    /// <exception cref="ExpressionSyntaxException">遇到无法识别的字符或未闭合的字面量。</exception>
    public static IReadOnlyList<Token> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lexer = new ExpressionLexer(text);
        var tokens = new List<Token>();

        while (true)
        {
            var token = lexer.Next();
            tokens.Add(token);
            if (token.Kind == TokenKind.End)
            {
                return tokens;
            }
        }
    }

    private Token Next()
    {
        SkipWhitespace();

        if (_position >= _text.Length)
        {
            return new Token(TokenKind.End, string.Empty, null, _position, 0);
        }

        var start = _position;
        var current = _text[_position];

        // 字符串
        if (current == '\'')
        {
            return ReadString(start);
        }

        // 数字（含以 . 开头的小数，但 . 后必须紧跟数字，否则是成员访问的点）
        if (char.IsAsciiDigit(current)
            || (current == '.' && _position + 1 < _text.Length && char.IsAsciiDigit(_text[_position + 1])))
        {
            return ReadNumber(start);
        }

        // 标识符与关键字
        if (IsIdentifierStart(current))
        {
            return ReadIdentifier(start);
        }

        // 变量 #name 与内联字典 #{
        if (current == '#')
        {
            if (_position + 1 < _text.Length && _text[_position + 1] == '{')
            {
                _position += 2;
                return new Token(TokenKind.HashBrace, "#{", null, start, 2);
            }

            return ReadVariable(start);
        }

        return ReadOperator(start, current);
    }

    private void SkipWhitespace()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
        {
            _position++;
        }
    }

    private Token ReadString(int start)
    {
        _position++; // 跳过起始引号
        var builder = new StringBuilder();

        while (true)
        {
            if (_position >= _text.Length)
            {
                throw new ExpressionSyntaxException(
                    _text, start, "字符串未闭合，缺少结束单引号");
            }

            var ch = _text[_position];

            if (ch == '\'')
            {
                // 连续两个单引号表示一个单引号字符。
                if (_position + 1 < _text.Length && _text[_position + 1] == '\'')
                {
                    builder.Append('\'');
                    _position += 2;
                    continue;
                }

                _position++;
                break;
            }

            builder.Append(ch);
            _position++;
        }

        var value = builder.ToString();
        return new Token(TokenKind.String, value, value, start, _position - start);
    }

    private Token ReadNumber(int start)
    {
        // 十六进制
        if (_text[_position] == '0'
            && _position + 1 < _text.Length
            && (_text[_position + 1] == 'x' || _text[_position + 1] == 'X'))
        {
            _position += 2;
            var hexStart = _position;
            while (_position < _text.Length && Uri.IsHexDigit(_text[_position]))
            {
                _position++;
            }

            if (_position == hexStart)
            {
                throw new ExpressionSyntaxException(_text, start, "十六进制字面量缺少数字");
            }

            var hexText = _text[hexStart.._position];
            var hexValue = long.Parse(hexText, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Token(TokenKind.Number, _text[start.._position], NormalizeInteger(hexValue), start, _position - start);
        }

        var hasDot = false;
        var hasExponent = false;

        while (_position < _text.Length)
        {
            var ch = _text[_position];

            if (char.IsAsciiDigit(ch))
            {
                _position++;
                continue;
            }

            if (ch == '.' && !hasDot && !hasExponent
                && _position + 1 < _text.Length && char.IsAsciiDigit(_text[_position + 1]))
            {
                hasDot = true;
                _position++;
                continue;
            }

            if ((ch == 'e' || ch == 'E') && !hasExponent)
            {
                hasExponent = true;
                _position++;

                if (_position < _text.Length && (_text[_position] == '+' || _text[_position] == '-'))
                {
                    _position++;
                }

                continue;
            }

            break;
        }

        var suffix = '\0';
        if (_position < _text.Length && IsNumberSuffix(_text[_position]))
        {
            suffix = char.ToLowerInvariant(_text[_position]);
            _position++;
        }

        var raw = _text[start.._position];
        var numeric = raw.TrimEnd('d', 'D', 'm', 'M', 'f', 'F', 'l', 'L');

        object value;
        if (suffix == 'm')
        {
            value = decimal.Parse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        else if (suffix == 'l')
        {
            value = long.Parse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        else if (suffix == 'd' || suffix == 'f' || hasDot || hasExponent)
        {
            value = double.Parse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        else
        {
            var integer = long.Parse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture);
            value = NormalizeInteger(integer);
        }

        return new Token(TokenKind.Number, raw, value, start, _position - start);
    }

    /// <summary>整数优先用 <see cref="int"/>，超出范围才用 <see cref="long"/>。</summary>
    /// <remarks>
    /// 必须显式转成 <c>object</c>：三元表达式会把 <c>int</c> 分支提升为 <c>long</c>，
    /// 结果所有整数都变成 <c>long</c>，与「优先 int」的语义相反。
    /// </remarks>
    private static object NormalizeInteger(long value)
        => value is >= int.MinValue and <= int.MaxValue ? (object)(int)value : value;

    private Token ReadIdentifier(int start)
    {
        while (_position < _text.Length && IsIdentifierPart(_text[_position]))
        {
            _position++;
        }

        var text = _text[start.._position];
        var kind = text switch
        {
            "true" => TokenKind.True,
            "false" => TokenKind.False,
            "null" => TokenKind.Null,
            _ => TokenKind.Identifier,
        };

        object? value = kind switch
        {
            TokenKind.True => true,
            TokenKind.False => false,
            _ => null,
        };

        return new Token(kind, text, value, start, _position - start);
    }

    private Token ReadVariable(int start)
    {
        _position++; // 跳过 #
        var nameStart = _position;

        while (_position < _text.Length && IsIdentifierPart(_text[_position]))
        {
            _position++;
        }

        if (_position == nameStart)
        {
            throw new ExpressionSyntaxException(_text, start, "'#' 后缺少变量名");
        }

        var name = _text[nameStart.._position];
        return new Token(TokenKind.Variable, name, name, start, _position - start);
    }

    private Token ReadOperator(int start, char current)
    {
        _position++;

        switch (current)
        {
            case '+':
                return new Token(TokenKind.Plus, "+", null, start, 1);
            case '-':
                return new Token(TokenKind.Minus, "-", null, start, 1);
            case '*':
                return new Token(TokenKind.Star, "*", null, start, 1);
            case '/':
                return new Token(TokenKind.Slash, "/", null, start, 1);
            case '%':
                return new Token(TokenKind.Percent, "%", null, start, 1);
            case '^':
                return new Token(TokenKind.Caret, "^", null, start, 1);
            case '(':
                return new Token(TokenKind.LeftParen, "(", null, start, 1);
            case ')':
                return new Token(TokenKind.RightParen, ")", null, start, 1);
            case '[':
                return new Token(TokenKind.LeftBracket, "[", null, start, 1);
            case ']':
                return new Token(TokenKind.RightBracket, "]", null, start, 1);
            case '{':
                return new Token(TokenKind.LeftBrace, "{", null, start, 1);
            case '}':
                return new Token(TokenKind.RightBrace, "}", null, start, 1);
            case ',':
                return new Token(TokenKind.Comma, ",", null, start, 1);
            case ';':
                return new Token(TokenKind.Semicolon, ";", null, start, 1);
            case ':':
                return new Token(TokenKind.Colon, ":", null, start, 1);
            case '.':
                return new Token(TokenKind.Dot, ".", null, start, 1);
            case '?':
                return new Token(TokenKind.Question, "?", null, start, 1);
            case '$':
                return new Token(TokenKind.Dollar, "$", null, start, 1);
            case '@':
                {
                    // ReadOperator 已经把 _position 移到 '@' 之后，不要再自增，
                    // 否则会吞掉名字的第一个字符（@orderService 变成 @rderService）。
                    if (_position < _text.Length && _text[_position] == '(')
                    {
                        var open = _position;
                        var close = _text.IndexOf(')', open);
                        if (close < 0)
                        {
                            throw new ExpressionSyntaxException(_text, start, "'@(' 未闭合，缺少 ')'");
                        }

                        var typeName = _text[(open + 1)..close].Trim();
                        _position = close + 1;
                        return new Token(TokenKind.At, typeName, typeName, start, _position - start);
                    }

                    var nameStart = _position;
                    while (_position < _text.Length && IsIdentifierPart(_text[_position]))
                    {
                        _position++;
                    }

                    if (_position == nameStart)
                    {
                        throw new ExpressionSyntaxException(_text, start, "'@' 后缺少 Bean 名或类型");
                    }

                    var name = _text[nameStart.._position];
                    return new Token(TokenKind.At, name, name, start, _position - start);
                }
            case '!':
                return Match('=', TokenKind.BangEqual, "!=", start) ?? new Token(TokenKind.Bang, "!", null, start, 1);
            case '=':
                return Match('=', TokenKind.EqualEqual, "==", start) ?? new Token(TokenKind.Assign, "=", null, start, 1);
            case '<':
                return Match('=', TokenKind.LessEqual, "<=", start) ?? new Token(TokenKind.Less, "<", null, start, 1);
            case '>':
                return Match('=', TokenKind.GreaterEqual, ">=", start) ?? new Token(TokenKind.Greater, ">", null, start, 1);
            case '&':
                return Match('&', TokenKind.AmpAmp, "&&", start)
                    ?? throw new ExpressionSyntaxException(_text, start, "单个 '&' 不是合法运算符，逻辑与请用 'and' 或 '&&'");
            case '|':
                return Match('|', TokenKind.PipePipe, "||", start)
                    ?? throw new ExpressionSyntaxException(_text, start, "单个 '|' 不是合法运算符，逻辑或请用 'or' 或 '||'");
            default:
                throw new ExpressionSyntaxException(_text, start, $"无法识别的字符 '{current}'");
        }
    }

    private Token? Match(char expected, TokenKind kind, string text, int start)
    {
        if (_position >= _text.Length || _text[_position] != expected)
        {
            return null;
        }

        _position++;
        return new Token(kind, text, null, start, 2);
    }

    private static bool IsIdentifierStart(char ch) => char.IsLetter(ch) || ch == '_';

    private static bool IsIdentifierPart(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private static bool IsNumberSuffix(char ch) => ch is 'd' or 'D' or 'm' or 'M' or 'f' or 'F' or 'l' or 'L';
}
