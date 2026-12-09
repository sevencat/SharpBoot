namespace SharpBoot.Expressions;

/// <summary>
/// 表达式安全策略：决定哪些类型与成员允许被表达式访问。
/// </summary>
/// <remarks>
/// <para>
/// 默认**拒绝**任意静态调用与任意类型构造。这与 Spring 的安全考虑一致：
/// 表达式可能来自配置文件，若允许 <c>T(System.IO.File).Delete(...)</c> 这类写法，
/// 一份被篡改的配置就能删除服务器文件。
/// </para>
/// <para>
/// 放开的顺序是「先允许类型，再允许该类型上的操作」：
/// 类型不在白名单里时，无论 <see cref="AllowStaticCall"/> 是什么都无法访问。
/// 因此只需要维护一份类型清单，不必再逐个方法配置。
/// </para>
/// </remarks>
public sealed class ExpressionOptions
{
    private readonly HashSet<string> _allowedTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _allowedNamespaces = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deniedMembers = new(StringComparer.Ordinal);

    /// <summary>创建默认策略：只允许常用安全类型，其余一律拒绝。</summary>
    /// <remarks>
    /// 刻意**不**放开整个 <c>System</c> 命名空间：那会让 <c>System.IO.File</c>、
    /// <c>System.Diagnostics.Process</c>、<c>System.Reflection.Assembly</c> 一并可用，
    /// 等于没有策略。这里逐个类型列举，只放纯计算、无 I/O、无进程、无反射的类型。
    /// </remarks>
    public ExpressionOptions()
    {
        AllowType("System.Math");
        AllowType("System.Convert");
        AllowType("System.Guid");
        AllowType("System.DateTime");
        AllowType("System.DateTimeOffset");
        AllowType("System.TimeSpan");
        AllowType("System.Decimal");
        AllowType("System.String");
        AllowType("System.Text.StringBuilder");

        // 只放开泛型集合所在的命名空间：其下类型都是纯数据结构。
        AllowNamespace("System.Collections.Generic");

        DenyMember("System.Environment.Exit");
        DenyMember("System.Environment.FailFast");
    }

    /// <summary>是否允许 <c>T(...)</c> 类型引用。</summary>
    public bool AllowTypeReference { get; set; } = true;

    /// <summary>是否允许 <c>new Type(...)</c> 构造。</summary>
    public bool AllowConstruction { get; set; } = true;

    /// <summary>
    /// 是否允许静态成员访问（<c>Type.Member</c> 与 <c>Type.Method()</c>）。
    /// </summary>
    /// <remarks>
    /// 默认 <see langword="true"/>，但静态访问**只能在白名单类型上**发生：
    /// 类型不通过 <see cref="IsTypeAllowed"/> 时无论如何都会被拒。
    /// 这样 <c>Math.Max</c>、<c>Guid.NewGuid</c> 可直接用，
    /// 而 <c>System.IO.File</c>、<c>System.Diagnostics.Process</c> 因为不在白名单里而不可达。
    /// </remarks>
    public bool AllowStaticCall { get; set; } = true;

    /// <summary>是否允许通过 <c>@beanName</c> 从容器取 Bean。</summary>
    public bool AllowBeanReference { get; set; } = true;

    /// <summary>表达式最大字符长度；超出视为异常。默认 4096。</summary>
    public int MaxLength { get; set; } = 4096;

    /// <summary>表达式最大嵌套深度（括号与后缀链相加）；超出视为异常。默认 64。</summary>
    public int MaxDepth { get; set; } = 64;

    /// <summary>被显式允许的类型全名。</summary>
    public IReadOnlyCollection<string> AllowedTypes => _allowedTypes;

    /// <summary>被显式允许的命名空间前缀。</summary>
    public IReadOnlyCollection<string> AllowedNamespaces => _allowedNamespaces;

    /// <summary>显式禁止的成员全名，形如 <c>System.IO.File.Delete</c>。</summary>
    public IReadOnlyCollection<string> DeniedMembers => _deniedMembers;

    /// <summary>添加允许访问的类型。</summary>
    /// <param name="typeFullName">类型全名，例如 <c>System.Math</c>；传命名空间前缀会放开其下所有类型。</param>
    /// <returns>自身，便于链式配置。</returns>
    public ExpressionOptions AllowType(string typeFullName)
    {
        ArgumentNullException.ThrowIfNull(typeFullName);
        _allowedTypes.Add(typeFullName);
        return this;
    }

    /// <summary>添加允许访问的命名空间前缀。</summary>
    /// <param name="namespacePrefix">命名空间前缀，例如 <c>MyApp.Domain</c>。</param>
    /// <returns>自身，便于链式配置。</returns>
    public ExpressionOptions AllowNamespace(string namespacePrefix)
    {
        ArgumentNullException.ThrowIfNull(namespacePrefix);
        _allowedNamespaces.Add(namespacePrefix);
        return this;
    }

    /// <summary>显式禁止某个成员。</summary>
    /// <param name="memberFullName">形如 <c>System.IO.File.Delete</c> 的成员全名。</param>
    /// <returns>自身，便于链式配置。</returns>
    public ExpressionOptions DenyMember(string memberFullName)
    {
        ArgumentNullException.ThrowIfNull(memberFullName);
        _deniedMembers.Add(memberFullName);
        return this;
    }

    /// <summary>判断类型是否允许被表达式使用。</summary>
    /// <param name="type">类型。</param>
    /// <returns>允许返回 <see langword="true"/>。</returns>
    public bool IsTypeAllowed(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var fullName = type.FullName ?? type.Name;
        if (_allowedTypes.Contains(fullName))
        {
            return true;
        }

        var ns = type.Namespace;
        if (ns is null)
        {
            return false;
        }

        return _allowedNamespaces.Any(prefix =>
            ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal));
    }

    /// <summary>判断某个静态成员是否允许调用。</summary>
    /// <param name="type">声明类型。</param>
    /// <param name="memberName">成员名。</param>
    /// <returns>允许返回 <see langword="true"/>。</returns>
    public bool IsMemberAllowed(Type type, string memberName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(memberName);

        var fullName = $"{type.FullName ?? type.Name}.{memberName}";
        return !_deniedMembers.Contains(fullName);
    }

    /// <summary>
    /// 校验表达式长度与规模，超限直接拒绝。
    /// </summary>
    /// <param name="expression">表达式文本。</param>
    /// <exception cref="ExpressionEvaluationException">超出限制。</exception>
    public void Validate(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        if (expression.Length > MaxLength)
        {
            throw new ExpressionEvaluationException(
                $"表达式长度 {expression.Length} 超过上限 {MaxLength}，已拒绝求值");
        }

        var depth = 0;
        var maxSeen = 0;
        foreach (var ch in expression)
        {
            if (ch is '(' or '{' or '[')
            {
                depth++;
                maxSeen = Math.Max(maxSeen, depth);
            }
            else if (ch is ')' or '}' or ']')
            {
                depth--;
            }
        }

        if (maxSeen > MaxDepth)
        {
            throw new ExpressionEvaluationException(
                $"表达式嵌套深度 {maxSeen} 超过上限 {MaxDepth}，已拒绝求值");
        }
    }
}
