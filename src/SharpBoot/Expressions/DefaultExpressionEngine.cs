using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using SharpBoot.Abstractions;

namespace SharpBoot.Expressions;

/// <summary>
/// 默认表达式引擎：SpEL 兼容子集。
/// </summary>
/// <remarks>
/// <para>
/// 当前覆盖字面量、变量、根对象属性、全部运算符（算术、关系、相等、逻辑、三元、赋值、
/// 表达式列表）与字符串/集合关系运算符。
/// </para>
/// <para>
/// 成员访问链、方法调用、<c>T()</c>/<c>new</c>、内联集合与聚合函数由后续任务补齐；
/// 遇到未支持的语法时抛 <see cref="ExpressionEvaluationException"/> 并指明位置，
/// 而不是静默返回 <see langword="null"/>——静默失败在配置注入场景里极难排查。
/// </para>
/// </remarks>
public sealed class DefaultExpressionEngine : IExpressionEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private readonly ExpressionOptions _options;

    /// <summary>创建实例。</summary>
    public DefaultExpressionEngine()
        : this(new ExpressionOptions())
    {
    }

    /// <summary>创建实例。</summary>
    /// <param name="options">安全策略。</param>
    public DefaultExpressionEngine(ExpressionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>当前使用的安全策略。</summary>
    public ExpressionOptions Options => _options;

    /// <inheritdoc />
    public ExpressionCapabilities Capabilities
        => ExpressionCapabilities.Operators
            | ExpressionCapabilities.MemberAccess
            | ExpressionCapabilities.MethodCall
            | ExpressionCapabilities.TypeReference
            | ExpressionCapabilities.Construction
            | ExpressionCapabilities.Projection
            | ExpressionCapabilities.Aggregation;

    /// <inheritdoc />
    public object? Evaluate(string expression, IExpressionContext context)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(context);

        _options.Validate(expression);

        var node = ExpressionParser.Parse(expression);
        return Evaluate(node, context);
    }

    /// <inheritdoc />
    public bool TryEvaluate(string expression, IExpressionContext context, out object? value)
    {
        try
        {
            value = Evaluate(expression, context);
            return true;
        }
        catch (Exception ex) when (ex is ExpressionException or FormatException or InvalidCastException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>求值已解析的语法树。</summary>
    /// <param name="node">根节点。</param>
    /// <param name="context">上下文。</param>
    /// <returns>结果。</returns>
    public object? Evaluate(ExpressionNode node, IExpressionContext context)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);

        return node switch
        {
            LiteralNode literal => literal.Value,
            VariableNode variable => ResolveVariable(variable, context),
            IdentifierNode identifier => ResolveRootMember(identifier, context),
            MemberNode member => ResolveMember(member, context),
            IndexNode index => ResolveIndex(index, context),
            CallNode call => InvokeCall(call, context),
            TypeNode type => ResolveType(type),
            NewNode @new => Construct(@new, context),
            ListNode list => EvaluateList(list, context),
            MapNode map => EvaluateMap(map, context),
            BeanNode bean => ResolveBean(bean, context),
            CollectionNode collection => EvaluateCollection(collection, context),
            AggregationNode aggregation => EvaluateAggregation(aggregation, context),
            UnaryNode unary => EvaluateUnary(unary, context),
            BinaryNode binary => EvaluateBinary(binary, context),
            ConditionalNode conditional => EvaluateConditional(conditional, context),
            SequenceNode sequence => EvaluateSequence(sequence, context),
            AssignNode assign => EvaluateAssign(assign, context),
            _ => throw new ExpressionEvaluationException($"不支持的语法节点：{node.GetType().Name}"),
        };
    }

    private object? ResolveVariable(VariableNode node, IExpressionContext context)
    {
        if (node.Name is "root" or "this")
        {
            return context.Root;
        }

        if (context.Variables.TryGetValue(node.Name, out var value))
        {
            return value;
        }

        throw new ExpressionEvaluationException(
            $"变量 '#{node.Name}' 不存在（位置 {node.Position}）。可用变量："
            + (context.Variables.Count == 0 ? "<无>" : string.Join(", ", context.Variables.Keys)));
    }

    private object? ResolveRootMember(IdentifierNode node, IExpressionContext context)
    {
        var root = context.Root
            ?? throw new ExpressionEvaluationException(
                $"表达式引用了 '{node.Name}'，但根对象为 null（位置 {node.Position}）");

        return GetMemberValue(root, node.Name, node.Position);
    }

    private object? ResolveMember(MemberNode node, IExpressionContext context)
    {
        var target = Evaluate(node.Target, context)
            ?? throw new ExpressionEvaluationException(
                $"访问成员 '{node.Name}' 时目标为 null（位置 {node.Position}）");

        return GetMemberValue(target, node.Name, node.Position);
    }

    /// <summary>按名字取属性或字段，忽略大小写。</summary>
    private static object? GetMemberValue(object target, string name, int position)
    {
        var type = target.GetType();
        var member = ReflectionCache.FindMember(type, name)
            ?? throw new ExpressionEvaluationException(
                $"类型 {type.Name} 上找不到属性或字段 '{name}'（位置 {position}）");

        return member switch
        {
            PropertyInfo property => property.GetValue(target),
            FieldInfo field => field.GetValue(target),
            _ => throw new ExpressionEvaluationException(
                $"成员 '{name}' 既不是属性也不是字段（位置 {position}）"),
        };
    }

    private object? ResolveIndex(IndexNode node, IExpressionContext context)
    {
        var target = Evaluate(node.Target, context)
            ?? throw new ExpressionEvaluationException(
                $"索引访问时目标为 null（位置 {node.Position}）");

        var index = Evaluate(node.Index, context);

        switch (target)
        {
            case Array array:
                var arrayIndex = ToInt(index, node.Position);
                if (arrayIndex < 0 || arrayIndex >= array.Length)
                {
                    throw new ExpressionEvaluationException(
                        $"索引 {arrayIndex} 超出数组范围 [0, {array.Length - 1}]（位置 {node.Position}）");
                }

                return array.GetValue(arrayIndex);

            case string text:
                var textIndex = ToInt(index, node.Position);
                if (textIndex < 0 || textIndex >= text.Length)
                {
                    throw new ExpressionEvaluationException(
                        $"索引 {textIndex} 超出字符串范围 [0, {text.Length - 1}]（位置 {node.Position}）");
                }

                return text[textIndex];

            case IDictionary dictionary:
                if (index is null || !dictionary.Contains(index))
                {
                    throw new ExpressionEvaluationException(
                        $"字典中不存在键 '{index}'（位置 {node.Position}）");
                }

                return dictionary[index];

            case IList list:
                var listIndex = ToInt(index, node.Position);
                if (listIndex < 0 || listIndex >= list.Count)
                {
                    throw new ExpressionEvaluationException(
                        $"索引 {listIndex} 超出列表范围 [0, {list.Count - 1}]（位置 {node.Position}）");
                }

                return list[listIndex];

            default:
                throw new ExpressionEvaluationException(
                    $"类型 {target.GetType().Name} 不支持索引访问（位置 {node.Position}）");
        }
    }

    private static int ToInt(object? value, int position) => value switch
    {
        int number => number,
        long number => checked((int)number),
        string text when int.TryParse(text, out var parsed) => parsed,
        _ => throw new ExpressionEvaluationException(
            $"索引必须是整数，实际是 {Describe(value)}（位置 {position}）"),
    };

    private object? InvokeCall(CallNode node, IExpressionContext context)
    {
        var arguments = new object?[node.Arguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Evaluate(node.Arguments[i], context);
        }

        // 静态调用：T(Type).Method(...) 或 TypeName.Method(...)。
        if (node.Target is null && node.StaticType is not null)
        {
            var staticType = ResolveType(node.StaticType);
            EnsureStaticAllowed(staticType, node.MethodName, node.Position);
            return InvokeStatic(staticType, node.MethodName, arguments, node.Position);
        }

        // 裸调用：Join('!') 在根对象上调用。
        if (node.Target is null && node.StaticType is null)
        {
            var receiver = context.Root
                ?? throw new ExpressionEvaluationException(
                    $"调用 '{node.MethodName}' 需要根对象，但根对象为 null（位置 {node.Position}）");

            return InvokeInstance(receiver, node.MethodName, arguments, node.Position);
        }

        // T(Foo).Bar()：目标链的根是显式类型引用，直接按静态调用处理。
        // 不能先去求值——T(Foo) 求值得到的是 Type 对象，在它上面找 Bar 必然失败。
        // 注意这里只认 TypeNode 根，不按名字猜测：裸标识符可能既是属性名也是类型名。
        if (node.Target is TypeNode directType)
        {
            var resolved = ResolveType(directType);
            EnsureStaticAllowed(resolved, node.MethodName, node.Position);
            return InvokeStatic(resolved, node.MethodName, arguments, node.Position);
        }

        if (node.Target is MemberNode { Target: TypeNode typeRoot } memberTarget)
        {
            var explicitType = ResolveType(typeRoot);
            EnsureStaticAllowed(explicitType, memberTarget.Name, node.Position);
            return InvokeStatic(explicitType, memberTarget.Name, arguments, node.Position);
        }

        object? target;
        try
        {
            target = Evaluate(node.Target!, context);
        }
        catch (ExpressionEvaluationException)
        {
            // 形如 Math.Max(...) 或 Guid.NewGuid()：目标链解析失败时按「类型名.静态方法」重试。
            // 这是刻意保留的便利写法，代价是实例成员访问失败时会多一次类型查找。
            if (TryResolveStaticCall(node.Target, node.MethodName, arguments, node.Position, out var staticResult))
            {
                return staticResult;
            }

            throw;
        }

        if (target is null)
        {
            // 目标为 null 时同样尝试静态解析，例如用户写了 Guid.NewGuid();
            if (TryResolveStaticCall(node.Target, node.MethodName, arguments, node.Position, out var staticResult))
            {
                return staticResult;
            }

            throw new ExpressionEvaluationException(
                $"调用方法 '{node.MethodName}' 时目标为 null（位置 {node.Position}）");
        }

        // 集合聚合：`.count()` / `.sort()` 这类写法优先按聚合语义处理，
        // 即使目标类型上存在同名实例方法也不例外——`List<T>.Sort()` 返回 void，
        // 在表达式里毫无用处，按聚合处理才符合「对集合做运算」的预期。
        // 静态调用（如 `Math.Max`）在上面的静态解析分支已经返回，不会走到这里。
        if (AggregationFunctions.IsKnown(node.MethodName))
        {
            return EvaluateAggregation(target, node.MethodName.ToLowerInvariant(), arguments, node.Position);
        }

        return InvokeInstance(target, node.MethodName, arguments, node.Position);
    }

    private bool TryResolveStaticCall(
        ExpressionNode? target,
        string methodName,
        object?[] arguments,
        int position,
        out object? result)
    {
        result = null;

        var typeName = FlattenTypeName(target);
        if (typeName is null)
        {
            return false;
        }

        var type = TypeResolver.Resolve(typeName);
        if (type is null)
        {
            return false;
        }

        EnsureStaticAllowed(type, methodName, position);

        result = InvokeStatic(type, methodName, arguments, position);
        return true;
    }

    /// <summary>
    /// 把 <c>A.B.C</c> 这样的成员链拼回类型名；链上出现变量或调用时返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// <see cref="TypeNode"/> 也算类型链的一环：<c>T(Foo).Bar()</c> 里的 <c>T(Foo)</c>
    /// 本身就代表类型，展开后应当得到 <c>Foo</c> 而不是继续在 <see cref="Type"/> 对象上找实例方法。
    /// </remarks>
    private static string? FlattenTypeName(ExpressionNode? node) => node switch
    {
        TypeNode type => type.TypeName,
        IdentifierNode identifier => identifier.Name,
        MemberNode member => FlattenTypeName(member.Target) is { } prefix
            ? $"{prefix}.{member.Name}"
            : null,
        _ => null,
    };

    private static object? InvokeInstance(object target, string name, object?[] arguments, int position)
    {
        var type = target.GetType();
        var candidates = ReflectionCache.FindMethods(type, name, arguments.Length);

        if (candidates.Length == 0)
        {
            throw new ExpressionEvaluationException(
                $"类型 {type.Name} 上没有接受 {arguments.Length} 个参数的方法 '{name}'（位置 {position}）");
        }

        var method = OverloadResolver.SelectMethod(candidates, arguments, $"类型 {type.Name} 上的方法 {name}");
        OverloadResolver.Coerce(method.GetParameters(), arguments);

        try
        {
            return method.Invoke(target, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ExpressionEvaluationException(
                $"调用 {type.Name}.{name} 时抛出异常：{ex.InnerException.Message}（位置 {position}）", ex.InnerException);
        }
    }

    private static object? InvokeStatic(Type type, string name, object?[] arguments, int position)
    {
        var candidates = type
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase)
            .Where(method => string.Equals(method.Name, name, StringComparison.OrdinalIgnoreCase))
            .Where(method => method.GetParameters().Length == arguments.Length)
            .Where(method => !method.IsGenericMethodDefinition)
            .ToArray();

        if (candidates.Length == 0)
        {
            throw new ExpressionEvaluationException(
                $"类型 {type.Name} 上没有接受 {arguments.Length} 个参数的静态方法 '{name}'（位置 {position}）");
        }

        var method = OverloadResolver.SelectMethod(candidates, arguments, $"类型 {type.Name} 上的静态方法 {name}");
        OverloadResolver.Coerce(method.GetParameters(), arguments);

        try
        {
            return method.Invoke(null, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ExpressionEvaluationException(
                $"调用 {type.Name}.{name} 时抛出异常：{ex.InnerException.Message}（位置 {position}）", ex.InnerException);
        }
    }

    private static Type ResolveType(TypeNode node)
    {
        var type = TypeResolver.Resolve(node.TypeName, node.AssemblyName)
            ?? throw new ExpressionEvaluationException(
                $"找不到类型 '{node.TypeName}'"
                + (node.AssemblyName is null ? string.Empty : $"（程序集 {node.AssemblyName}）")
                + $"（位置 {node.Position}）");

        return type;
    }

    /// <summary>
    /// 按安全策略校验类型是否允许使用。
    /// </summary>
    /// <param name="type">类型。</param>
    /// <param name="position">位置，用于错误消息。</param>
    /// <exception cref="ExpressionEvaluationException">策略禁止。</exception>
    private void EnsureTypeAllowed(Type type, int position)
    {
        if (_options.IsTypeAllowed(type))
        {
            return;
        }

        throw new ExpressionEvaluationException(
            $"安全策略禁止访问类型 '{type.FullName}'（位置 {position}）。"
            + "如需放开，请通过 ExpressionOptions.AllowType 或 AllowNamespace 显式声明");
    }

    /// <summary>按安全策略校验静态成员访问。</summary>
    /// <param name="type">声明类型。</param>
    /// <param name="memberName">成员名。</param>
    /// <param name="position">位置。</param>
    private void EnsureStaticAllowed(Type type, string memberName, int position)
    {
        if (!_options.AllowStaticCall)
        {
            throw new ExpressionEvaluationException(
                $"安全策略禁止静态成员访问 '{type.Name}.{memberName}'（位置 {position}）。"
                + "如需放开，请设置 ExpressionOptions.AllowStaticCall = true");
        }

        EnsureTypeAllowed(type, position);

        if (!_options.IsMemberAllowed(type, memberName))
        {
            throw new ExpressionEvaluationException(
                $"安全策略显式禁止成员 '{type.FullName}.{memberName}'（位置 {position}）");
        }
    }

    private object Construct(NewNode node, IExpressionContext context)
    {
        if (!_options.AllowConstruction)
        {
            throw new ExpressionEvaluationException(
                $"安全策略禁止对象构造（位置 {node.Position}）。"
                + "如需放开，请设置 ExpressionOptions.AllowConstruction = true");
        }

        var type = ResolveType(node.Type);
        EnsureTypeAllowed(type, node.Position);

        var arguments = new object?[node.Arguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Evaluate(node.Arguments[i], context);
        }

        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new ExpressionEvaluationException(
                $"类型 {type.Name} 没有公开构造器（位置 {node.Position}）");
        }

        var constructor = OverloadResolver.SelectConstructor(constructors, arguments, type.Name);
        OverloadResolver.Coerce(constructor.GetParameters(), arguments);

        try
        {
            return constructor.Invoke(arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new ExpressionEvaluationException(
                $"构造 {type.Name} 时抛出异常：{ex.InnerException.Message}（位置 {node.Position}）", ex.InnerException);
        }
    }

    /// <summary>
    /// 从容器解析 Bean。
    /// </summary>
    /// <param name="node">Bean 引用节点。</param>
    /// <param name="context">上下文，需提供容器。</param>
    /// <returns>Bean 实例。</returns>
    private object? ResolveBean(BeanNode node, IExpressionContext context)
    {
        if (!_options.AllowBeanReference)
        {
            throw new ExpressionEvaluationException(
                $"安全策略禁止 Bean 引用 '@{node.Reference}'（位置 {node.Position}）");
        }

        var container = context.Container
            ?? throw new ExpressionEvaluationException(
                $"表达式引用了 Bean '@{node.Reference}'，但求值上下文没有容器（位置 {node.Position}）");

        // 类型引用形如 @(My.Namespace.IService)：按类型解析。
        // 这里不再校验类型白名单——安全边界是「哪些 Bean 已注册」，
        // 由应用自己的注册决定，而不是表达式的类型访问策略。
        if (node.IsTypeReference)
        {
            var type = TypeResolver.Resolve(node.Reference)
                ?? throw new ExpressionEvaluationException(
                    $"找不到类型 '{node.Reference}'（位置 {node.Position}）");

            return container.ResolveOptional(ServiceKey.Of(type))
                ?? throw new ExpressionEvaluationException(
                    $"容器中没有类型 '{node.Reference}' 的 Bean（位置 {node.Position}）");
        }

        // 名称引用形如 @orderService：按名解析，回退到按类型名推导。
        var byName = container.ResolveOptionalByName(node.Reference);
        if (byName is not null)
        {
            return byName;
        }

        if (TypeResolver.Resolve(node.Reference) is { } named)
        {
            var byType = container.ResolveOptional(ServiceKey.Of(named));
            if (byType is not null)
            {
                return byType;
            }
        }

        throw new ExpressionEvaluationException(
            $"容器中找不到 Bean '@{node.Reference}'（位置 {node.Position}）");
    }

    private List<object?> EvaluateList(ListNode node, IExpressionContext context)    {
        var list = new List<object?>(node.Items.Count);
        foreach (var item in node.Items)
        {
            list.Add(Evaluate(item, context));
        }

        return list;
    }

    private Dictionary<object, object?> EvaluateMap(MapNode node, IExpressionContext context)
    {
        var map = new Dictionary<object, object?>();
        for (var i = 0; i < node.Keys.Count; i++)
        {
            var key = Evaluate(node.Keys[i], context)
                ?? throw new ExpressionEvaluationException(
                    $"内联字典的键不能为 null（位置 {node.Keys[i].Position}）");

            map[key] = Evaluate(node.Values[i], context);
        }

        return map;
    }

    private object? EvaluateCollection(CollectionNode node, IExpressionContext context)
    {
        var target = Evaluate(node.Target, context)
            ?? throw new ExpressionEvaluationException(
                $"集合运算的目标为 null（位置 {node.Position}）");

        var elements = Enumerate(target, node.Position);

        switch (node.Operator)
        {
            case CollectionOperator.Select:
                var selected = new List<object?>();
                foreach (var element in elements)
                {
                    var result = Evaluate(node.Body, new ElementContext(context, element));
                    if (ToBoolean(result, node.Position))
                    {
                        selected.Add(element);
                    }
                }

                return selected;

            case CollectionOperator.Project:
                var projected = new List<object?>();
                foreach (var element in elements)
                {
                    projected.Add(Evaluate(node.Body, new ElementContext(context, element)));
                }

                return projected;

            case CollectionOperator.First:
                foreach (var element in elements)
                {
                    if (ToBoolean(Evaluate(node.Body, new ElementContext(context, element)), node.Position))
                    {
                        return element;
                    }
                }

                return null;

            case CollectionOperator.Last:
                object? last = null;
                foreach (var element in elements)
                {
                    if (ToBoolean(Evaluate(node.Body, new ElementContext(context, element)), node.Position))
                    {
                        last = element;
                    }
                }

                return last;

            default:
                throw new ExpressionEvaluationException(
                    $"不支持的集合运算 '{node.Operator}'（位置 {node.Position}）");
        }
    }

    private object? EvaluateAggregation(AggregationNode node, IExpressionContext context)
    {
        var target = Evaluate(node.Target, context)
            ?? throw new ExpressionEvaluationException(
                $"聚合函数 {node.Function}() 的目标为 null（位置 {node.Position}）");

        var arguments = new object?[node.Arguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Evaluate(node.Arguments[i], context);
        }

        return EvaluateAggregation(target, node.Function, arguments, node.Position);
    }

    private object? EvaluateAggregation(object target, string function, object?[] arguments, int position)
    {
        var elements = Enumerate(target, position).ToList();

        switch (function)
        {
            case "count":
                return elements.Count;

            case "sum":
                return Aggregate(elements, position);

            case "average":
                {
                    if (elements.Count == 0)
                    {
                        return 0.0;
                    }

                    var total = Aggregate(elements, position);
                    return System.Convert.ToDouble(total, CultureInfo.InvariantCulture) / elements.Count;
                }

            case "min":
                return Extreme(elements, position, static comparison => comparison < 0);

            case "max":
                return Extreme(elements, position, static comparison => comparison > 0);

            case "nonnull":
                return elements.Where(static element => element is not null).ToList();

            case "distinct":
                {
                    // distinct(true) 保留一个 null，distinct() 与 distinct(false) 丢弃 null。
                    var keepNull = arguments.Length > 0 && arguments[0] is true;

                    var result = new List<object?>();
                    var seen = new HashSet<object>();
                    var nullAdded = false;

                    foreach (var element in elements)
                    {
                        if (element is null)
                        {
                            if (keepNull && !nullAdded)
                            {
                                result.Add(null);
                                nullAdded = true;
                            }

                            continue;
                        }

                        if (seen.Add(element))
                        {
                            result.Add(element);
                        }
                    }

                    return result;
                }

            case "sort":
                return elements.OrderBy(static element => element, Comparer<object?>.Default).ToList();

            default:
                throw new ExpressionEvaluationException(
                    $"不支持的聚合函数 '{function}()'（位置 {position}）");
        }
    }

    private static object Aggregate(List<object?> elements, int position)
    {
        object? total = null;
        foreach (var element in elements)
        {
            if (element is null)
            {
                continue;
            }

            if (!Numeric.IsNumeric(element))
            {
                throw new ExpressionEvaluationException(
                    $"sum()/average() 只能作用于数值集合，遇到 {Describe(element)}（位置 {position}）");
            }

            total = total is null ? element : Add(total, element, position);
        }

        // 空集合求和返回 0，与 SpEL 一致，避免调用方到处判 null。
        return total ?? 0;
    }

    private static object? Extreme(
        List<object?> elements,
        int position,
        Func<int, bool> better)
    {
        object? best = null;

        foreach (var element in elements)
        {
            if (element is null)
            {
                continue;
            }

            if (best is null)
            {
                best = element;
                continue;
            }

            if (better(CompareForAggregate(element, best, position)))
            {
                best = element;
            }
        }

        return best;
    }

    private static int CompareForAggregate(object best, object candidate, int position)
    {
        if (Numeric.IsNumeric(best) && Numeric.IsNumeric(candidate))
        {
            return Numeric.Compare(best, candidate);
        }

        if (best is string left && candidate is string right)
        {
            return string.Compare(left, right, StringComparison.Ordinal);
        }

        if (best is IComparable comparable && best.GetType() == candidate.GetType())
        {
            return comparable.CompareTo(candidate);
        }

        throw new ExpressionEvaluationException(
            $"无法比较 {Describe(best)} 与 {Describe(candidate)}（位置 {position}）");
    }

    /// <summary>
    /// 把目标展开成元素序列；字符串按字符展开，字典按键值对展开。
    /// </summary>
    private static IEnumerable<object?> Enumerate(object target, int position) => target switch
    {
        string text => text.Select(static ch => (object?)ch),
        IDictionary dictionary => dictionary.Cast<DictionaryEntry>()
            .Select(static entry => (object?)entry),
        IEnumerable enumerable => enumerable.Cast<object?>(),
        _ => throw new ExpressionEvaluationException(
            $"类型 {target.GetType().Name} 不是可枚举集合（位置 {position}）"),
    };

    private object? EvaluateUnary(UnaryNode node, IExpressionContext context)
    {
        var operand = Evaluate(node.Operand, context);

        if (node.Operator == "not")
        {
            return !ToBoolean(operand, node.Position);
        }

        if (!Numeric.IsNumeric(operand))
        {
            throw new ExpressionEvaluationException(
                $"一元 '-' 需要数值，实际是 {Describe(operand)}（位置 {node.Position}）");
        }

        var type = Numeric.Promote(operand!, operand!);
        return type == typeof(double)
            ? -System.Convert.ToDouble(operand, CultureInfo.InvariantCulture)
            : type == typeof(decimal)
                ? -System.Convert.ToDecimal(operand, CultureInfo.InvariantCulture)
                : type == typeof(long)
                    ? -System.Convert.ToInt64(operand, CultureInfo.InvariantCulture)
                    : -System.Convert.ToInt32(operand, CultureInfo.InvariantCulture);
    }

    private object? EvaluateBinary(BinaryNode node, IExpressionContext context)
    {
        // 逻辑与或必须先短路：右侧可能有副作用或对 null 敏感。
        if (node.Operator is "and" or "or")
        {
            var left = ToBoolean(Evaluate(node.Left, context), node.Position);

            if (node.Operator == "and")
            {
                return left && ToBoolean(Evaluate(node.Right, context), node.Position);
            }

            return left || ToBoolean(Evaluate(node.Right, context), node.Position);
        }

        var leftValue = Evaluate(node.Left, context);
        var rightValue = Evaluate(node.Right, context);

        return node.Operator switch
        {
            "+" => Add(leftValue, rightValue, node.Position),
            "-" => Subtract(leftValue, rightValue, node.Position),
            "*" => Multiply(leftValue, rightValue, node.Position),
            "/" => Divide(leftValue, rightValue, node.Position),
            "%" => Modulo(leftValue, rightValue, node.Position),
            "^" => Power(leftValue, rightValue, node.Position),
            "xor" => ToBoolean(leftValue, node.Position) ^ ToBoolean(rightValue, node.Position),
            "==" => AreEqual(leftValue, rightValue),
            "!=" => !AreEqual(leftValue, rightValue),
            "<" => Compare(leftValue, rightValue, node.Position, static result => result < 0),
            "<=" => Compare(leftValue, rightValue, node.Position, static result => result <= 0),
            ">" => Compare(leftValue, rightValue, node.Position, static result => result > 0),
            ">=" => Compare(leftValue, rightValue, node.Position, static result => result >= 0),
            "in" => Contains(rightValue, leftValue, node.Position),
            "like" => Like(leftValue, rightValue, node.Position),
            "matches" => Matches(leftValue, rightValue, node.Position),
            "between" => Between(leftValue, rightValue, node.Position),
            "is" => IsType(leftValue, rightValue, node.Position),
            _ => throw new ExpressionEvaluationException(
                $"不支持的运算符 '{node.Operator}'（位置 {node.Position}）"),
        };
    }

    private object? EvaluateConditional(ConditionalNode node, IExpressionContext context)
    {
        var condition = ToBoolean(Evaluate(node.Condition, context), node.Position);
        return Evaluate(condition ? node.WhenTrue : node.WhenFalse, context);
    }

    private object? EvaluateSequence(SequenceNode node, IExpressionContext context)
    {
        object? last = null;
        foreach (var item in node.Items)
        {
            last = Evaluate(item, context);
        }

        return last;
    }

    private object? EvaluateAssign(AssignNode node, IExpressionContext context)
    {
        var value = Evaluate(node.Value, context);
        context.Variables[node.Name] = value;
        return value;
    }

    #region 算术

    private static object Add(object? left, object? right, int position)
    {
        // 字符串拼接优先：任一侧是字符串就按文本拼接，这与 SpEL 一致。
        if (left is string || right is string)
        {
            return ToText(left) + ToText(right);
        }

        if (left is DateTime dateTime)
        {
            return right switch
            {
                TimeSpan span => dateTime + span,
                _ => ThrowAdd(left, right, position),
            };
        }

        if (left is TimeSpan leftSpan)
        {
            return right switch
            {
                TimeSpan rightSpan => leftSpan + rightSpan,
                _ => ThrowAdd(left, right, position),
            };
        }

        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'+' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        var type = Numeric.Promote(left!, right!);
        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(left) + System.Convert.ToDecimal(right);
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left) + System.Convert.ToDouble(right);
        }

        if (type == typeof(long))
        {
            return System.Convert.ToInt64(left) + System.Convert.ToInt64(right);
        }

        return System.Convert.ToInt32(left) + System.Convert.ToInt32(right);
    }

    private static object ThrowAdd(object? left, object? right, int position)
        => throw new ExpressionEvaluationException(
            $"'+' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");

    private static object Subtract(object? left, object? right, int position)
    {
        if (left is DateTime leftDate)
        {
            return right switch
            {
                DateTime rightDate => leftDate - rightDate,
                TimeSpan span => leftDate - span,
                _ => throw new ExpressionEvaluationException(
                    $"'-' 不支持 DateTime 与 {Describe(right)}（位置 {position}）"),
            };
        }

        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'-' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        var type = Numeric.Promote(left!, right!);
        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(left) - System.Convert.ToDecimal(right);
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left) - System.Convert.ToDouble(right);
        }

        if (type == typeof(long))
        {
            return System.Convert.ToInt64(left) - System.Convert.ToInt64(right);
        }

        return System.Convert.ToInt32(left) - System.Convert.ToInt32(right);
    }

    private static object Multiply(object? left, object? right, int position)
    {
        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'*' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        var type = Numeric.Promote(left!, right!);
        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(left) * System.Convert.ToDecimal(right);
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left) * System.Convert.ToDouble(right);
        }

        if (type == typeof(long))
        {
            return System.Convert.ToInt64(left) * System.Convert.ToInt64(right);
        }

        return System.Convert.ToInt32(left) * System.Convert.ToInt32(right);
    }

    private static object Divide(object? left, object? right, int position)
    {
        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'/' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        var type = Numeric.Promote(left!, right!);

        if (type == typeof(decimal))
        {
            var divisor = System.Convert.ToDecimal(right);
            if (divisor == 0m)
            {
                throw new ExpressionEvaluationException($"除数为零（位置 {position}）");
            }

            return System.Convert.ToDecimal(left) / divisor;
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left) / System.Convert.ToDouble(right);
        }

        if (type == typeof(long))
        {
            var divisor = System.Convert.ToInt64(right);
            if (divisor == 0L)
            {
                throw new ExpressionEvaluationException($"除数为零（位置 {position}）");
            }

            return System.Convert.ToInt64(left) / divisor;
        }

        var intDivisor = System.Convert.ToInt32(right);
        if (intDivisor == 0)
        {
            throw new ExpressionEvaluationException($"除数为零（位置 {position}）");
        }

        return System.Convert.ToInt32(left) / intDivisor;
    }

    private static object Modulo(object? left, object? right, int position)
    {
        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'%' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        var type = Numeric.Promote(left!, right!);
        if (type == typeof(decimal))
        {
            return System.Convert.ToDecimal(left) % System.Convert.ToDecimal(right);
        }

        if (type == typeof(double))
        {
            return System.Convert.ToDouble(left) % System.Convert.ToDouble(right);
        }

        if (type == typeof(long))
        {
            return System.Convert.ToInt64(left) % System.Convert.ToInt64(right);
        }

        return System.Convert.ToInt32(left) % System.Convert.ToInt32(right);
    }

    private static object Power(object? left, object? right, int position)
    {
        if (!Numeric.IsNumeric(left) || !Numeric.IsNumeric(right))
        {
            throw new ExpressionEvaluationException(
                $"'^' 不支持 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        return Math.Pow(
            System.Convert.ToDouble(left, CultureInfo.InvariantCulture),
            System.Convert.ToDouble(right, CultureInfo.InvariantCulture));
    }

    #endregion

    #region 关系与逻辑

    private static bool AreEqual(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (Numeric.IsNumeric(left) && Numeric.IsNumeric(right))
        {
            return Numeric.AreEqual(left, right);
        }

        if (left is string leftText && right is string rightText)
        {
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        return left.Equals(right);
    }

    private static bool Compare(object? left, object? right, int position, Func<int, bool> predicate)
    {
        if (left is null || right is null)
        {
            throw new ExpressionEvaluationException(
                $"比较运算的操作数不能为 null（位置 {position}）");
        }

        if (Numeric.IsNumeric(left) && Numeric.IsNumeric(right))
        {
            return predicate(Numeric.Compare(left, right));
        }

        if (left is string leftText && right is string rightText)
        {
            return predicate(string.Compare(leftText, rightText, StringComparison.Ordinal));
        }

        if (left is IComparable comparable && left.GetType() == right.GetType())
        {
            return predicate(comparable.CompareTo(right));
        }

        throw new ExpressionEvaluationException(
            $"无法比较 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
    }

    private static bool ToBoolean(object? value, int position) => value switch
    {
        bool flag => flag,
        null => throw new ExpressionEvaluationException($"此处需要布尔值，实际是 null（位置 {position}）"),
        string text => bool.TryParse(text, out var parsed)
            ? parsed
            : throw new ExpressionEvaluationException(
                $"此处需要布尔值，实际是字符串 '{text}'（位置 {position}）"),
        _ => throw new ExpressionEvaluationException(
            $"此处需要布尔值，实际是 {Describe(value)}（位置 {position}）"),
    };

    #endregion

    #region 关系运算符

    private static bool Contains(object? container, object? item, int position)
    {
        switch (container)
        {
            case null:
                throw new ExpressionEvaluationException($"'in' 的右操作数为 null（位置 {position}）");

            case string text:
                return text.Contains(ToText(item), StringComparison.Ordinal);

            case IDictionary dictionary:
                return item is not null && dictionary.Contains(item);

            case IEnumerable enumerable:
                foreach (var element in enumerable)
                {
                    if (AreEqual(element, item))
                    {
                        return true;
                    }
                }

                return false;

            default:
                throw new ExpressionEvaluationException(
                    $"'in' 的右操作数必须是集合或字符串，实际是 {Describe(container)}（位置 {position}）");
        }
    }

    private static bool Like(object? left, object? right, int position)
    {
        if (left is not string text || right is not string pattern)
        {
            throw new ExpressionEvaluationException(
                $"'like' 需要两个字符串，实际是 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        // 同时接受 SQL 风格（% _）与通配符风格（* ?）：
        // 表达式里写 `*Service` 更符合 .NET / 包名匹配的习惯。
        var regex = "^" + Regex.Escape(pattern)
            .Replace("%", ".*", StringComparison.Ordinal)
            .Replace("_", ".", StringComparison.Ordinal)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\?", ".", StringComparison.Ordinal) + "$";

        return Regex.IsMatch(text, regex, RegexOptions.Singleline, RegexTimeout);
    }

    private static bool Matches(object? left, object? right, int position)
    {
        if (left is not string text || right is not string pattern)
        {
            throw new ExpressionEvaluationException(
                $"'matches' 需要两个字符串，实际是 {Describe(left)} 与 {Describe(right)}（位置 {position}）");
        }

        try
        {
            // 带超时：表达式来自注解，不能让一条恶意正则拖死启动。
            return Regex.IsMatch(text, pattern, RegexOptions.None, RegexTimeout);
        }
        catch (ArgumentException ex)
        {
            throw new ExpressionEvaluationException(
                $"'matches' 的正则表达式无效（位置 {position}）：{ex.Message}", ex);
        }
    }

    private static bool Between(object? value, object? range, int position)
    {
        if (range is not IEnumerable enumerable || range is string)
        {
            throw new ExpressionEvaluationException(
                $"'between' 的右操作数必须是两个元素的集合（位置 {position}）");
        }

        var bounds = new List<object?>();
        foreach (var element in enumerable)
        {
            bounds.Add(element);
        }

        if (bounds.Count != 2)
        {
            throw new ExpressionEvaluationException(
                $"'between' 需要恰好两个边界，实际收到 {bounds.Count} 个（位置 {position}）");
        }

        return Compare(value, bounds[0], position, static result => result >= 0)
            && Compare(value, bounds[1], position, static result => result <= 0);
    }

    private static bool IsType(object? value, object? typeOperand, int position)
    {
        var targetType = typeOperand as Type
            ?? (typeOperand is string typeName ? Type.GetType(typeName, throwOnError: false) : null)
            ?? throw new ExpressionEvaluationException(
                $"'is' 的右操作数必须可解析为类型（位置 {position}）");

        return value is not null && targetType.IsInstanceOfType(value);
    }

    #endregion

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"'{text}'",
        bool flag => flag ? "true" : "false",
        _ => $"{value.GetType().Name} {value}",
    };

    /// <summary>转为拼接用的文本：字符串原样，其它按不变文化格式化。</summary>
    private static string ToText(object? value)
        => value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
}
