namespace SharpBoot.Expressions;

/// <summary>
/// 语法分析器：把词法单元序列组装成语法树。
/// </summary>
/// <remarks>
/// <para>
/// 用优先级爬升（precedence climbing）而不是为每级写一个递归下降方法：
/// 运算符优先级集中在一张表里，加运算符只需加一行，不必改动调用链。
/// </para>
/// <para>
/// 优先级由高到低：一元 <c>!</c>/<c>-</c> → <c>^</c>（右结合）→ <c>* / %</c> →
/// <c>+ -</c> → 关系（<c>&lt; &lt;= &gt; &gt;=</c> 等）→ 相等（<c>== !=</c>）→
/// <c>and</c> → <c>xor</c> → <c>or</c> → <c>?:</c> → <c>=</c> → <c>;</c>。
/// </para>
/// </remarks>
public sealed class ExpressionParser
{
    private const int LowestPrecedence = 0;

    private readonly string _text;
    private readonly IReadOnlyList<Token> _tokens;
    private int _index;

    private ExpressionParser(string text, IReadOnlyList<Token> tokens)
    {
        _text = text;
        _tokens = tokens;
    }

    /// <summary>解析表达式文本。</summary>
    /// <param name="text">表达式文本。</param>
    /// <returns>语法树根节点。</returns>
    /// <exception cref="ExpressionSyntaxException">语法错误。</exception>
    public static ExpressionNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var tokens = ExpressionLexer.Tokenize(text);
        var parser = new ExpressionParser(text, tokens);
        var node = parser.ParseSequence();

        if (parser.Peek().Kind != TokenKind.End)
        {
            throw parser.Error(parser.Peek(), $"表达式末尾存在多余内容 '{parser.Peek().Text}'");
        }

        return node;
    }

    /// <summary>解析为语法树，失败时不抛异常。</summary>
    /// <param name="text">表达式文本。</param>
    /// <param name="node">语法树。</param>
    /// <param name="error">错误说明。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    public static bool TryParse(string text, out ExpressionNode? node, out string? error)
    {
        try
        {
            node = Parse(text);
            error = null;
            return true;
        }
        catch (ExpressionSyntaxException ex)
        {
            node = null;
            error = ex.Message;
            return false;
        }
    }

    private ExpressionNode ParseSequence()
    {
        var first = ParseAssignment();

        if (Peek().Kind != TokenKind.Semicolon)
        {
            return first;
        }

        var items = new List<ExpressionNode> { first };
        while (Match(TokenKind.Semicolon))
        {
            // 允许结尾多一个分号：`(a; b;)` 常见于手写表达式。
            if (Peek().Kind is TokenKind.End or TokenKind.RightParen)
            {
                break;
            }

            items.Add(ParseAssignment());
        }

        return new SequenceNode { Items = items, Position = first.Position };
    }

    private ExpressionNode ParseAssignment()
    {
        var left = ParseConditional();

        if (Peek().Kind != TokenKind.Assign)
        {
            return left;
        }

        var assign = Advance();

        if (left is not VariableNode variable)
        {
            throw Error(assign, "只有 #变量 可以被赋值");
        }

        var value = ParseAssignment();
        return new AssignNode { Name = variable.Name, Value = value, Position = variable.Position };
    }

    private ExpressionNode ParseConditional()
    {
        var condition = ParseBinary(LowestPrecedence);

        if (Peek().Kind != TokenKind.Question)
        {
            return condition;
        }

        var question = Advance();
        var whenTrue = ParseAssignment();

        if (!Match(TokenKind.Colon))
        {
            throw Error(Peek(), "三元表达式缺少 ':'");
        }

        var whenFalse = ParseAssignment();

        return new ConditionalNode
        {
            Condition = condition,
            WhenTrue = whenTrue,
            WhenFalse = whenFalse,
            Position = question.Position,
        };
    }

    private ExpressionNode ParseBinary(int minPrecedence)
    {
        var left = ParseUnary();

        while (true)
        {
            var token = Peek();
            if (!TryGetBinaryOperator(token, out var op, out var precedence, out var rightAssociative))
            {
                return left;
            }

            if (precedence < minPrecedence)
            {
                return left;
            }

            Advance();
            var right = ParseBinary(rightAssociative ? precedence : precedence + 1);

            left = new BinaryNode
            {
                Operator = op,
                Left = left,
                Right = right,
                Position = token.Position,
            };
        }
    }

    private ExpressionNode ParseUnary()
    {
        var token = Peek();

        if (token.Kind is TokenKind.Bang or TokenKind.Minus)
        {
            Advance();
            var operand = ParseUnary();
            return new UnaryNode
            {
                Operator = token.Kind == TokenKind.Bang ? "not" : "-",
                Operand = operand,
                Position = token.Position,
            };
        }

        // `not` 关键字同样是一元运算。
        if (token.Kind == TokenKind.Identifier && token.Text == "not")
        {
            Advance();
            var operand = ParseUnary();
            return new UnaryNode { Operator = "not", Operand = operand, Position = token.Position };
        }

        return ParsePostfix();
    }

    /// <summary>
    /// 解析后缀链：<c>a.b[0].c(1)</c>。
    /// </summary>
    /// <remarks>
    /// 后缀是左结合、可无限叠加的，因此用一个循环而不是递归：
    /// 每消费一个后缀就把当前节点包成新的目标，直到遇到非后缀记号。
    /// </remarks>
    private ExpressionNode ParsePostfix()
    {
        var node = ParsePrimary();

        while (true)
        {
            var token = Peek();

            if (token.Kind == TokenKind.Dot)
            {
                Advance();

                // 集合运算：.?{...} .!{...} .^{...} .${...}
                if (TryParseCollectionOperator(node, token.Position, out var collection))
                {
                    node = collection!;
                    continue;
                }

                var name = Peek();
                if (name.Kind is not (TokenKind.Identifier or TokenKind.True or TokenKind.False
                    or TokenKind.Null))
                {
                    throw Error(name, "'.' 之后需要成员名");
                }

                Advance();

                node = new MemberNode { Target = node, Name = name.Text, Position = token.Position };

                // 成员名后紧跟 '(' 时是方法调用。
                if (Peek().Kind == TokenKind.LeftParen)
                {
                    node = new CallNode
                    {
                        Target = node is MemberNode member ? member.Target : node,
                        MethodName = name.Text,
                        Arguments = ParseArguments(),
                        Position = token.Position,
                    };
                }

                continue;
            }

            if (token.Kind == TokenKind.LeftBracket)
            {
                Advance();
                var index = ParseSequence();
                if (!Match(TokenKind.RightBracket))
                {
                    throw Error(Peek(), "缺少 ']'");
                }

                node = new IndexNode { Target = node, Index = index, Position = token.Position };
                continue;
            }

            if (token.Kind == TokenKind.LeftParen && node is TypeNode typeNode)
            {
                // T(TypeName)(args)：对类型节点直接调用视为构造。
                node = new NewNode
                {
                    Type = typeNode,
                    Arguments = ParseArguments(),
                    Position = token.Position,
                };
                continue;
            }

            if (token.Kind == TokenKind.LeftParen && node is IdentifierNode identifierNode)
            {
                // 裸方法调用：Join('!') 等价于在根对象上调用 Join。
                // Target 与 StaticType 都为空即表示「在根对象上调用」。
                node = new CallNode
                {
                    Target = null,
                    StaticType = null,
                    MethodName = identifierNode.Name,
                    Arguments = ParseArguments(),
                    Position = identifierNode.Position,
                };
                continue;
            }

            return node;
        }
    }

    /// <summary>
    /// 解析 <c>.?{}</c>、<c>.!{}</c>、<c>.^{}</c>、<c>.${}</c> 四种集合运算符。
    /// </summary>
    /// <param name="target">左操作数。</param>
    /// <param name="position">点号位置。</param>
    /// <param name="node">解析结果。</param>
    /// <returns>匹配到集合运算符返回 <see langword="true"/>。</returns>
    private bool TryParseCollectionOperator(ExpressionNode target, int position, out ExpressionNode? node)
    {
        node = null;
        var operatorToken = Peek();

        var kind = operatorToken.Kind switch
        {
            TokenKind.Question => CollectionOperator.Select,
            TokenKind.Bang => CollectionOperator.Project,
            TokenKind.Caret => CollectionOperator.First,
            TokenKind.Dollar => CollectionOperator.Last,
            _ => (CollectionOperator?)null,
        };

        if (kind is null)
        {
            return false;
        }

        Advance();

        if (!Match(TokenKind.LeftBrace))
        {
            throw Error(Peek(), "集合运算符之后需要 '{'");
        }

        var body = ParseSequence();

        if (!Match(TokenKind.RightBrace))
        {
            throw Error(Peek(), "集合运算符缺少 '}'");
        }

        node = new CollectionNode
        {
            Target = target,
            Operator = kind.Value,
            Body = body,
            Position = position,
        };

        return true;
    }

    private static bool IsAggregationFunction(string name)
        => AggregationFunctions.IsKnown(name);

    private IReadOnlyList<ExpressionNode> ParseArguments()
    {
        if (!Match(TokenKind.LeftParen))
        {
            throw Error(Peek(), "缺少 '('");
        }

        var arguments = new List<ExpressionNode>();
        if (Match(TokenKind.RightParen))
        {
            return arguments;
        }

        while (true)
        {
            arguments.Add(ParseAssignment());

            if (!Match(TokenKind.Comma))
            {
                break;
            }
        }

        if (!Match(TokenKind.RightParen))
        {
            throw Error(Peek(), "参数列表缺少 ')'");
        }

        return arguments;
    }

    private ExpressionNode ParsePrimary()
    {
        var token = Peek();

        switch (token.Kind)
        {
            case TokenKind.Number:
            case TokenKind.String:
                Advance();
                return new LiteralNode { Value = token.Value, Position = token.Position };

            case TokenKind.True:
                Advance();
                return new LiteralNode { Value = true, Position = token.Position };

            case TokenKind.False:
                Advance();
                return new LiteralNode { Value = false, Position = token.Position };

            case TokenKind.Null:
                Advance();
                return new LiteralNode { Value = null, Position = token.Position };

            case TokenKind.Variable:
                Advance();
                return new VariableNode { Name = token.Text, Position = token.Position };

            case TokenKind.At:
                Advance();
                return new BeanNode
                {
                    Reference = token.Text,
                    IsTypeReference = token.Text.Contains('.', StringComparison.Ordinal),
                    Position = token.Position,
                };

            case TokenKind.Identifier:
                return ParseIdentifier(token);

            case TokenKind.LeftParen:
                Advance();
                var inner = ParseSequence();
                if (!Match(TokenKind.RightParen))
                {
                    throw Error(Peek(), "缺少 ')'");
                }

                return inner;

            case TokenKind.LeftBrace:
                return ParseList();

            case TokenKind.HashBrace:
                return ParseMap();

            case TokenKind.End:
                throw Error(token, "表达式意外结束");

            default:
                throw Error(token, $"此处不应该是 '{token.Text}'");
        }
    }

    private ExpressionNode ParseIdentifier(Token token)
    {
        // new Type(args)
        if (token.Text == "new")
        {
            Advance();
            var type = ParseTypeName();
            return new NewNode
            {
                Type = type,
                Arguments = Peek().Kind == TokenKind.LeftParen ? ParseArguments() : [],
                Position = token.Position,
            };
        }

        if (IsReservedKeyword(token.Text))
        {
            throw Error(token, $"关键字 '{token.Text}' 不能作为值使用");
        }

        Advance();

        // T(TypeName) 是类型引用；单独一个 T 也可能是属性名，因此只在后跟 '(' 时当类型。
        if (token.Text == "T" && Peek().Kind == TokenKind.LeftParen)
        {
            return ParseTypeReference(token.Position);
        }

        return new IdentifierNode { Name = token.Text, Position = token.Position };
    }

    private TypeNode ParseTypeReference(int position)
    {
        Advance(); // 跳过 '('

        var first = Peek();
        if (first.Kind is not TokenKind.Identifier)
        {
            throw Error(first, "T(...) 中需要类型名");
        }

        Advance();
        var typeName = first.Text;

        // 允许点分命名空间。
        while (Peek().Kind == TokenKind.Dot)
        {
            Advance();
            var part = Peek();
            if (part.Kind is not TokenKind.Identifier)
            {
                throw Error(part, "类型名中点号后需要标识符");
            }

            Advance();
            typeName += "." + part.Text;
        }

        string? assemblyName = null;
        if (Match(TokenKind.Comma))
        {
            var assembly = Peek();
            if (assembly.Kind != TokenKind.Identifier)
            {
                throw Error(assembly, "T(...) 的程序集名需要标识符");
            }

            Advance();
            assemblyName = assembly.Text;
        }

        if (!Match(TokenKind.RightParen))
        {
            throw Error(Peek(), "T(...) 缺少 ')'");
        }

        return new TypeNode { TypeName = typeName, AssemblyName = assemblyName, Position = position };
    }

    private TypeNode ParseTypeName()
    {
        var first = Peek();
        if (first.Kind is not TokenKind.Identifier)
        {
            throw Error(first, "new 之后需要类型名");
        }

        Advance();
        var typeName = first.Text;

        while (Peek().Kind == TokenKind.Dot)
        {
            Advance();
            var part = Peek();
            if (part.Kind is not TokenKind.Identifier)
            {
                throw Error(part, "类型名中点号后需要标识符");
            }

            Advance();
            typeName += "." + part.Text;
        }

        return new TypeNode { TypeName = typeName, Position = first.Position };
    }

    private ListNode ParseList()
    {
        var open = Advance(); // 跳过 '{'
        var items = new List<ExpressionNode>();

        if (Match(TokenKind.RightBrace))
        {
            return new ListNode { Items = items, Position = open.Position };
        }

        while (true)
        {
            items.Add(ParseAssignment());

            if (!Match(TokenKind.Comma))
            {
                break;
            }
        }

        if (!Match(TokenKind.RightBrace))
        {
            throw Error(Peek(), "内联列表缺少 '}'");
        }

        return new ListNode { Items = items, Position = open.Position };
    }

    private MapNode ParseMap()
    {
        var open = Advance(); // 跳过 '#{'
        var keys = new List<ExpressionNode>();
        var values = new List<ExpressionNode>();

        if (Match(TokenKind.RightBrace))
        {
            return new MapNode { Keys = keys, Values = values, Position = open.Position };
        }

        while (true)
        {
            keys.Add(ParseAssignment());

            if (!Match(TokenKind.Colon))
            {
                throw Error(Peek(), "内联字典的键后需要 ':'");
            }

            values.Add(ParseAssignment());

            if (!Match(TokenKind.Comma))
            {
                break;
            }
        }

        if (!Match(TokenKind.RightBrace))
        {
            throw Error(Peek(), "内联字典缺少 '}'");
        }

        return new MapNode { Keys = keys, Values = values, Position = open.Position };
    }

    private static bool IsReservedKeyword(string text)
        => text is "and" or "or" or "xor" or "not" or "in" or "like" or "between" or "is"
            or "matches" or "new" or "true" or "false" or "null";

    private static bool TryGetBinaryOperator(
        Token token,
        out string op,
        out int precedence,
        out bool rightAssociative)
    {
        rightAssociative = false;

        (op, precedence) = token.Kind switch
        {
            TokenKind.Caret => ("^", 60),
            TokenKind.Star => ("*", 50),
            TokenKind.Slash => ("/", 50),
            TokenKind.Percent => ("%", 50),
            TokenKind.Plus => ("+", 40),
            TokenKind.Minus => ("-", 40),
            TokenKind.Less => ("<", 30),
            TokenKind.LessEqual => ("<=", 30),
            TokenKind.Greater => (">", 30),
            TokenKind.GreaterEqual => (">=", 30),
            TokenKind.EqualEqual => ("==", 25),
            TokenKind.BangEqual => ("!=", 25),
            TokenKind.AmpAmp => ("and", 20),
            TokenKind.PipePipe => ("or", 15),
            _ => (string.Empty, -1),
        };

        if (precedence > 0)
        {
            rightAssociative = op == "^";
            return true;
        }

        if (token.Kind != TokenKind.Identifier)
        {
            return false;
        }

        (op, precedence) = token.Text switch
        {
            "and" => ("and", 20),
            "xor" => ("xor", 18),
            "or" => ("or", 15),
            "in" => ("in", 30),
            "like" => ("like", 30),
            "between" => ("between", 30),
            "is" => ("is", 30),
            "matches" => ("matches", 30),
            _ => (string.Empty, -1),
        };

        return precedence > 0;
    }

    private Token Peek() => _tokens[_index];

    private Token Advance()
    {
        var token = _tokens[_index];
        if (token.Kind != TokenKind.End)
        {
            _index++;
        }

        return token;
    }

    private bool Match(TokenKind kind)
    {
        if (Peek().Kind != kind)
        {
            return false;
        }

        Advance();
        return true;
    }

    private ExpressionSyntaxException Error(Token token, string message)
        => new(_text, token.Position, message);
}
