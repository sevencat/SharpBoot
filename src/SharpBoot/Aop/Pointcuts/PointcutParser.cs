using System.Text;

namespace SharpBoot.Aop.Pointcuts;

/// <summary>
/// 切入点表达式解析器：AspectJ 子集。
/// </summary>
/// <remarks>
/// <para>
/// 支持的指示符：<c>execution</c>、<c>within</c>、<c>@annotation</c>、<c>@within</c>、
/// <c>@target</c>、<c>args</c>、<c>bean</c>、<c>true</c>。
/// 组合用 <c>&amp;&amp;</c>/<c>||</c>/<c>!</c> 或 <c>and</c>/<c>or</c>/<c>not</c>，支持括号。
/// </para>
/// <para>
/// 通配：<c>*</c> 匹配单段任意字符，<c>..</c> 匹配任意层级（类型）或任意参数（参数列表），
/// <c>+</c> 表示子类型。
/// </para>
/// <para>
/// 优先级：<c>!</c> 最高，其次 <c>&amp;&amp;</c>，最后 <c>||</c>。与 AspectJ 一致。
/// </para>
/// </remarks>
public sealed class PointcutParser
{
    private readonly string _text;
    private readonly IReadOnlyList<PointcutToken> _tokens;
    private int _index;

    private PointcutParser(string text, IReadOnlyList<PointcutToken> tokens)
    {
        _text = text;
        _tokens = tokens;
    }

    /// <summary>解析切入点表达式。</summary>
    /// <param name="expression">表达式文本。</param>
    /// <returns>语法树。</returns>
    /// <exception cref="PointcutSyntaxException">语法错误。</exception>
    public static PointcutNode Parse(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var tokens = PointcutLexer.Tokenize(expression);
        var parser = new PointcutParser(expression, tokens);
        var node = parser.ParseOr();

        if (parser.Peek().Kind != PointcutTokenKind.End)
        {
            throw parser.Error(parser.Peek(), $"表达式末尾存在多余内容 '{parser.Peek().Text}'");
        }

        return node;
    }

    /// <summary>尝试解析，失败时返回错误说明。</summary>
    /// <param name="expression">表达式文本。</param>
    /// <param name="node">语法树。</param>
    /// <param name="error">错误说明。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    public static bool TryParse(string expression, out PointcutNode? node, out string? error)
    {
        try
        {
            node = Parse(expression);
            error = null;
            return true;
        }
        catch (PointcutException ex)
        {
            node = null;
            error = ex.Message;
            return false;
        }
    }

    private PointcutNode ParseOr()
    {
        var left = ParseAnd();

        while (Peek().Kind == PointcutTokenKind.Or)
        {
            Advance();
            var right = ParseAnd();
            left = new OrNode { Left = left, Right = right, Position = left.Position };
        }

        return left;
    }

    private PointcutNode ParseAnd()
    {
        var left = ParseUnary();

        while (Peek().Kind == PointcutTokenKind.And)
        {
            Advance();
            var right = ParseUnary();
            left = new AndNode { Left = left, Right = right, Position = left.Position };
        }

        return left;
    }

    private PointcutNode ParseUnary()
    {
        if (Peek().Kind == PointcutTokenKind.Not)
        {
            var token = Advance();
            var operand = ParseUnary();
            return new NotNode { Operand = operand, Position = token.Position };
        }

        return ParsePrimary();
    }

    private PointcutNode ParsePrimary()
    {
        var token = Peek();

        if (token.Kind == PointcutTokenKind.LeftParen)
        {
            Advance();
            var inner = ParseOr();
            if (Peek().Kind != PointcutTokenKind.RightParen)
            {
                throw Error(Peek(), "缺少 ')'");
            }

            Advance();
            return inner;
        }

        if (token.Kind == PointcutTokenKind.At)
        {
            Advance();
            var name = Peek();
            if (name.Kind != PointcutTokenKind.Identifier)
            {
                throw Error(name, "'@' 之后需要注解指示符名");
            }

            Advance();
            return name.Text switch
            {
                "annotation" => ParseAnnotation(token.Position, static (t, a, p) => new AnnotationNode
                {
                    AttributeType = a,
                    Position = p,
                }),
                "within" => ParseAnnotation(token.Position, static (t, a, p) => new WithinAnnotationNode
                {
                    AttributeType = a,
                    Position = p,
                }),
                "target" => ParseAnnotation(token.Position, static (t, a, p) => new TargetAnnotationNode
                {
                    AttributeType = a,
                    Position = p,
                }),
                _ => throw Error(name, $"不支持的注解指示符 '@{name.Text}'"),
            };
        }

        if (token.Kind != PointcutTokenKind.Identifier)
        {
            throw Error(token, $"此处不应该是 '{token.Text}'");
        }

        Advance();
        return token.Text switch
        {
            "execution" => ParseExecution(token.Position),
            "within" => ParseWithin(token.Position),
            "args" => ParseArgs(token.Position),
            "bean" => ParseBean(token.Position),
            "true" => ParseTrue(token.Position),
            _ => throw Error(token, $"不支持的指示符 '{token.Text}'"),
        };
    }

    private PointcutNode ParseAnnotation(
        int position,
        Func<PointcutToken, PatternSegments, int, PointcutNode> factory)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "注解指示符之后需要 '('");
        }

        Advance();
        var pattern = ParseTypePattern();
        CloseParen();

        return factory(open, pattern, position);
    }

    private PointcutNode ParseExecution(int position)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "execution 之后需要 '('");
        }

        Advance();

        // 修饰符（public/private/protected）允许出现但被忽略：本框架只处理接口方法，
        // 可见性在代理层面已经确定，不需要再参与匹配。
        var token = Peek();
        if (token.Kind == PointcutTokenKind.Identifier
            && token.Text is "public" or "private" or "protected")
        {
            Advance();
        }

        var returnType = ParseTypePattern();

        // 方法名可能带声明类型前缀：`Type.method`、`My.Ns.Type.method` 或 `Type..method`。
        // 解析器把整串当作一个模式，这里按最后一段拆开：
        // 末段是方法名，前面的都是声明类型。用「拆最后一段」而不是「遇到第一个点就分」，
        // 因为全限定类型名里有多个点。
        var name = ParseTypePattern();
        var (declaringType, methodName) = SplitDeclaringType(name);

        // 方法名之后必须是参数列表的左括号；ParseParameterPatterns 假定它已被消费。
        if (Peek().Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(Peek(), "方法名之后需要参数列表 '('");
        }

        Advance();

        var (parameters, anyParameters, startsWithWildcard, endsWithWildcard) = ParseParameterPatterns();

        // 两层右括号：先关参数列表，再关 execution(...)。
        CloseParen();
        CloseParen();

        return new ExecutionNode
        {
            ReturnType = returnType,
            DeclaringType = declaringType,
            MethodName = methodName,
            Parameters = parameters,
            AnyParameters = anyParameters,
            ParametersStartWithWildcard = startsWithWildcard,
            ParametersEndWithWildcard = endsWithWildcard,
            Position = position,
        };
    }

    private PointcutNode ParseWithin(int position)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "within 之后需要 '('");
        }

        Advance();
        var type = ParseTypePattern();
        CloseParen();

        return new WithinNode { Type = type, Position = position };
    }

    private PointcutNode ParseArgs(int position)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "args 之后需要 '('");
        }

        Advance();

        var parameters = new List<PatternSegments>();
        var endsWithWildcard = false;

        if (Peek().Kind == PointcutTokenKind.RightParen)
        {
            Advance();
            return new ArgsNode { Parameters = parameters, Position = position };
        }

        // (..) 单独出现时表示任意参数。
        if (Peek().Kind == PointcutTokenKind.DoubleDot)
        {
            Advance();
            CloseParen();
            return new ArgsNode
            {
                Parameters = parameters,
                EndsWithWildcard = true,
                Position = position,
            };
        }

        while (true)
        {
            if (Peek().Kind == PointcutTokenKind.DoubleDot)
            {
                Advance();
                endsWithWildcard = true;
                break;
            }

            parameters.Add(ParseTypePattern());

            if (Peek().Kind != PointcutTokenKind.Comma)
            {
                break;
            }

            Advance();
        }

        CloseParen();

        return new ArgsNode
        {
            Parameters = parameters,
            EndsWithWildcard = endsWithWildcard,
            Position = position,
        };
    }

    private PointcutNode ParseBean(int position)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "bean 之后需要 '('");
        }

        Advance();
        var name = ParseTypePattern();
        CloseParen();

        return new BeanNode { Name = name, Position = position };
    }

    private PointcutNode ParseTrue(int position)
    {
        var open = Peek();
        if (open.Kind != PointcutTokenKind.LeftParen)
        {
            throw Error(open, "true 之后需要 '()'");
        }

        Advance();
        CloseParen();
        return new TrueNode { Position = position };
    }

    /// <summary>
    /// 把「声明类型 + 方法名」的模式拆成两段。
    /// </summary>
    /// <param name="name">解析出的完整模式。</param>
    /// <returns>声明类型（可能为空）与方法名。</returns>
    /// <remarks>
    /// 只拆最后一段：<c>My.Ns.OrderService.Submit</c> 的声明类型是 <c>My.Ns.OrderService</c>。
    /// 段列表里没有分隔信息时（例如 <c>*Submit</c> 这类单段模式），整串都算方法名。
    /// </remarks>
    private static (PatternSegments? DeclaringType, PatternSegments MethodName) SplitDeclaringType(
        PatternSegments name)
    {
        if (name.Segments.Count <= 1)
        {
            return (null, name);
        }

        // 末段是方法名；若末段是 `..`（形如 `Type..`）则无法拆分，原样当方法名。
        if (name.Segments[^1] == "..")
        {
            return (null, name);
        }

        var declaringSegments = name.Segments.Take(name.Segments.Count - 1).ToList();
        var methodSegments = new List<string> { name.Segments[^1] };

        // 重建文本用于诊断与 `+` 判断：段之间用 `.` 连接，`..` 段自身带两个点。
        var declaringText = string.Join(".", declaringSegments).Replace("...", "..", StringComparison.Ordinal);
        var methodText = string.Join(".", methodSegments);

        return (
            new PatternSegments { Segments = declaringSegments, Text = declaringText },
            new PatternSegments { Segments = methodSegments, Text = methodText });
    }

    /// <summary>
    /// 解析参数类型列表，支持 <c>..</c> 出现在开头、中间或结尾。
    /// </summary>
    /// <returns>参数模式、是否任意参数、是否以通配开头、是否以通配结尾。</returns>
    private (List<PatternSegments> Parameters, bool Any, bool StartsWithWildcard, bool EndsWithWildcard)
        ParseParameterPatterns()
    {
        var parameters = new List<PatternSegments>();
        var any = false;
        var startsWithWildcard = false;
        var endsWithWildcard = false;

        if (Peek().Kind == PointcutTokenKind.RightParen)
        {
            return (parameters, any, startsWithWildcard, endsWithWildcard);
        }

        if (Peek().Kind == PointcutTokenKind.DoubleDot)
        {
            Advance();
            any = true;
            startsWithWildcard = true;
            endsWithWildcard = true;

            // `(.., x)` 这种写法：.. 之后还有参数。
            if (Peek().Kind == PointcutTokenKind.Comma)
            {
                Advance();
                any = false;
                while (true)
                {
                    parameters.Add(ParseTypePattern());
                    if (Peek().Kind != PointcutTokenKind.Comma)
                    {
                        break;
                    }

                    Advance();
                }
            }

            return (parameters, any, startsWithWildcard, endsWithWildcard);
        }

        while (true)
        {
            if (Peek().Kind == PointcutTokenKind.DoubleDot)
            {
                Advance();
                endsWithWildcard = true;
                break;
            }

            parameters.Add(ParseTypePattern());

            if (Peek().Kind != PointcutTokenKind.Comma)
            {
                break;
            }

            Advance();
        }

        return (parameters, any, startsWithWildcard, endsWithWildcard);
    }

    /// <summary>
    /// 解析一段类型或方法名模式，把通配段收集为字符串列表。
    /// </summary>
    /// <remarks>
    /// 一段模式形如 <c>My.Ns.*Service</c> 或 <c>*</c> 或 <c>*Service+</c>。
    /// 做法是先把原始文本拼出来，再统一按 <c>.</c> / <c>..</c> 切段；
    /// 边拼边维护段列表会让 <c>*Service</c> 这种「星号紧跟标识符」的组合难以正确合并。
    /// </remarks>
    private PatternSegments ParseTypePattern()
    {
        var start = Peek().Position;
        var builder = new StringBuilder();

        while (true)
        {
            var token = Peek();

            // 空白是模式之间的分隔：`* Submit` 是「返回类型 + 方法名」，
            // 而 `My.Ns.Service` 没有空白、属于同一段。词法层丢弃了空白本身，
            // 因此靠 PrecededBySpace 判断。
            if (builder.Length > 0 && token.PrecededBySpace)
            {
                break;
            }

            switch (token.Kind)
            {
                case PointcutTokenKind.Star:
                    Advance();
                    builder.Append('*');
                    break;

                case PointcutTokenKind.Identifier:
                    Advance();
                    builder.Append(token.Text);
                    break;

                case PointcutTokenKind.Dot:
                    Advance();
                    builder.Append('.');
                    break;

                case PointcutTokenKind.DoubleDot:
                    Advance();
                    builder.Append("..");
                    break;

                case PointcutTokenKind.Plus:
                    Advance();
                    builder.Append('+');
                    break;

                default:
                    if (builder.Length == 0)
                    {
                        throw Error(token, "此处需要类型或方法名模式");
                    }

                    return BuildSegments(builder.ToString(), start);
            }

            if (Peek().Kind is PointcutTokenKind.LeftParen or PointcutTokenKind.Comma
                or PointcutTokenKind.RightParen or PointcutTokenKind.And or PointcutTokenKind.Or
                or PointcutTokenKind.End or PointcutTokenKind.At)
            {
                break;
            }
        }

        if (builder.Length == 0)
        {
            throw Error(Peek(), "此处需要类型或方法名模式");
        }

        return BuildSegments(builder.ToString(), start);
    }

    /// <summary>
    /// 把原始文本拆成段，保留 <c>..</c> 与通配语义。
    /// </summary>
    /// <param name="text">原始模式。</param>
    /// <param name="position">起始位置。</param>
    /// <returns>段集合。</returns>
    /// <remarks>
    /// 单点 <c>.</c> 只是分隔符，不进段列表；<c>..</c> 才是独立的一段。
    /// 这样 matcher 遍历段时不必判断「这一项是不是分隔符」。
    /// </remarks>
    private static PatternSegments BuildSegments(string text, int position)
    {
        _ = position;

        var segments = new List<string>();
        var buffer = new StringBuilder();

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];

            if (ch == '.')
            {
                if (buffer.Length > 0)
                {
                    segments.Add(buffer.ToString());
                    buffer.Clear();
                }

                if (i + 1 < text.Length && text[i + 1] == '.')
                {
                    segments.Add("..");
                    i++;
                }

                // 单点只是分隔符，不进段列表。
                continue;
            }

            buffer.Append(ch);
        }

        if (buffer.Length > 0)
        {
            segments.Add(buffer.ToString());
        }

        return new PatternSegments { Segments = segments, Text = text };
    }

    private void CloseParen()
    {
        if (Peek().Kind != PointcutTokenKind.RightParen)
        {
            throw Error(Peek(), "缺少 ')'");
        }

        Advance();
    }

    private PointcutToken Peek() => _tokens[_index];

    private PointcutToken Advance()
    {
        var token = _tokens[_index];
        if (token.Kind != PointcutTokenKind.End)
        {
            _index++;
        }

        return token;
    }

    private PointcutSyntaxException Error(PointcutToken token, string message)
        => new(_text, token.Position, message);
}
