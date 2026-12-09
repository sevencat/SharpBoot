using System.Reflection;
using SharpBoot.Abstractions;

namespace SharpBoot.Configuration;

/// <summary>
/// 一次强类型绑定的结果。
/// </summary>
public sealed class BindingResult
{
    /// <summary>绑定得到的实例；失败时为 <see langword="null"/>。</summary>
    public object? Value { get; init; }

    /// <summary>是否成功。</summary>
    public bool Succeeded => Value is not null;

    /// <summary>无法转换的键与原因，用于诊断。</summary>
    public IReadOnlyList<string> Failures { get; init; } = [];

    /// <summary>配置中不存在、因而保留默认值的键。</summary>
    public IReadOnlyList<string> UnmatchedKeys { get; init; } = [];

    /// <summary>错误消息；成功时为 <see langword="null"/>。</summary>
    public string? Error { get; init; }
}

/// <summary>
/// 把配置绑定到强类型对象。支持属性绑定与构造器绑定两种模式。
/// </summary>
/// <remarks>
/// <para>
/// 绑定规则：
/// </para>
/// <list type="bullet">
/// <item>属性名与配置键按 <c>:</c> 分段匹配，大小写不敏感；<c>storage.retry-count</c> 与
/// <c>Storage:RetryCount</c> 指向同一属性——连字符与下划线的差异由配置视图层归一化，
/// 绑定器本身不重复实现该规则。</item>
/// <item>嵌套对象递归绑定；集合按「键序号」或「逗号分隔字符串」两种写法都接受。</item>
/// <item>配置中缺失的属性保留类型默认值，不报错——这与 Spring 的宽松绑定一致。</item>
/// <item>构造器绑定（标了 <c>[ConstructorBinding]</c>）时参数名对应配置键。</item>
/// </list>
/// <para>
/// 不记录「哪些键没被用上」以外的信息，也没有任何反射缓存：绑定通常发生在启动期一次，
/// 缓存收益低于复杂度成本。
/// </para>
/// </remarks>
public static class ConfigurationBinder
{
    /// <summary>绑定到指定类型的新实例。</summary>
    /// <param name="view">配置视图。</param>
    /// <param name="prefix">配置前缀，例如 <c>storage</c>。</param>
    /// <param name="targetType">目标类型。</param>
    /// <param name="ignoreUnknownFields">是否忽略配置中存在但目标类型没有对应成员的键。</param>
    /// <returns>绑定结果。</returns>
    public static BindingResult Bind(
        IConfigurationView view,
        string prefix,
        Type targetType,
        bool ignoreUnknownFields = true)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(targetType);

        var section = new Section(view, prefix);
        if (!section.HasAnyValue())
        {
            return new BindingResult
            {
                Error = $"配置前缀 '{prefix}' 下没有任何配置项，无法绑定到 {targetType.Name}。",
            };
        }

        try
        {
            // 顶层也可能是集合或字典（[Value("${app.tags}")] IReadOnlyList<string>），
            // 因此统一交给 BindValue 分派，而不是直接进 BindComplex。
            var failures = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var (value, _) = BindValue(section, targetType, prefix, failures, used);

            if (value is null || failures.Count > 0)
            {
                // 有转换失败时不返回「半绑定」的实例：配置错值应该在启动期炸掉，
                // 而不是让应用带着默认值悄悄跑起来。
                return new BindingResult
                {
                    Failures = failures,
                    Error = failures.Count == 0
                        ? $"绑定 {targetType.Name} 失败：配置节 '{prefix}' 无法转换为目标类型。"
                        : $"绑定 {targetType.Name} 失败：{string.Join("；", failures)}",
                };
            }

            var unmatched = ignoreUnknownFields
                ? []
                : section
                    .Leaves()
                    .Where(leaf => !used.Contains(leaf.Key))
                    .Select(leaf => $"{prefix}:{leaf.Key}")
                    .ToList();

            return new BindingResult
            {
                Value = value,
                Failures = failures,
                UnmatchedKeys = unmatched,
                Error = unmatched.Count == 0
                    ? null
                    : $"配置中存在目标类型 {targetType.Name} 没有对应成员的键："
                        + string.Join(", ", unmatched),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new BindingResult { Error = $"绑定 {targetType.Name} 失败：{ex.Message}" };
        }
    }

    /// <summary>绑定到指定类型的新实例，失败时抛异常。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="view">配置视图。</param>
    /// <param name="prefix">配置前缀。</param>
    /// <param name="ignoreUnknownFields">是否忽略未知键。</param>
    /// <returns>实例。</returns>
    /// <exception cref="InjectionException">绑定失败。</exception>
    public static T BindOrThrow<T>(
        IConfigurationView view,
        string prefix,
        bool ignoreUnknownFields = true)
    {
        var result = Bind(view, prefix, typeof(T), ignoreUnknownFields);
        return result.Value is T typed
            ? typed
            : throw new InjectionException(result.Error ?? $"绑定 {typeof(T).Name} 失败。");
    }

    private static (object? Value, List<string> Failures, HashSet<string> Used) BindComplex(
        Section section,
        Type type,
        string path)
    {
        var failures = new List<string>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 构造器绑定：参数名映射配置键。
        var constructor = SelectBindingConstructor(type);
        if (constructor is not null)
        {
            var parameters = constructor.GetParameters();
            var arguments = new object?[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var name = parameter.Name ?? $"arg{i}";
                var child = section.Child(name);
                var (value, ok) = BindValue(child, parameter.ParameterType, $"{path}:{name}", failures, used);
                if (!ok && parameter.HasDefaultValue)
                {
                    value = parameter.DefaultValue;
                }

                arguments[i] = value;
            }

            try
            {
                return (constructor.Invoke(arguments), failures, used);
            }
            catch (TargetInvocationException ex)
            {
                failures.Add($"{path} 构造器抛出异常：{ex.InnerException?.Message ?? ex.Message}");
                return (null, failures, used);
            }
        }

        var instance = CreateInstance(type);
        if (instance is null)
        {
            failures.Add($"{path} 无法创建 {type.Name} 的实例（没有公开无参构造器）。");
            return (null, failures, used);
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        foreach (var property in type.GetProperties(flags))
        {
            if (!property.CanWrite || property.SetMethod is null || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var child = section.Child(property.Name);
            if (!child.HasAnyValue())
            {
                continue;
            }

            var (value, ok) = BindValue(child, property.PropertyType, $"{path}:{property.Name}", failures, used);
            if (ok && value is not null)
            {
                property.SetValue(instance, value);
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (field.IsInitOnly)
            {
                continue;
            }

            var child = section.Child(field.Name);
            if (!child.HasAnyValue())
            {
                continue;
            }

            var (value, ok) = BindValue(child, field.FieldType, $"{path}:{field.Name}", failures, used);
            if (ok && value is not null)
            {
                field.SetValue(instance, value);
            }
        }

        return (instance, failures, used);
    }

    private static (object? Value, bool Ok) BindValue(
        Section section,
        Type type,
        string path,
        List<string> failures,
        HashSet<string> used)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;

        // 字典：键来自子节点名，值按元素类型绑定。
        if (IsSupportedDictionary(underlying, out var valueType))
        {
            return BindDictionary(section, underlying, valueType, path, failures, used);
        }

        // 集合：既支持逗号分隔的标量，也支持按下标组织的子节点。
        if (underlying.IsArray || IsSupportedCollection(underlying, out _))
        {
            return BindCollection(section, underlying, path, failures);
        }

        // 复杂类型：递归绑定。
        if (!IsSimpleType(underlying))
        {
            if (!section.HasAnyValue())
            {
                return (null, false);
            }

            var (value, nestedFailures, nestedUsed) = BindComplex(section, underlying, path);
            failures.AddRange(nestedFailures);
            foreach (var key in nestedUsed)
            {
                used.Add(key);
            }

            return (value, value is not null);
        }

        var raw = section.Value;
        if (raw is null)
        {
            return (null, false);
        }

        used.Add(section.RelativePath);
        try
        {
            return (ConfigurationValueConverter.Convert(raw, type, path), true);
        }
        catch (InjectionException ex)
        {
            failures.Add(ex.Message);
            return (null, false);
        }
    }

    /// <summary>
    /// 绑定字典：每个子节点名是一个键，值按值类型绑定。
    /// </summary>
    /// <remarks>
    /// 键类型必须是 <see cref="string"/>：配置的层级结构天然是「名字 → 节点」，
    /// 非字符串键无法从节点名可靠还原（<c>1</c> 到底是 <c>int</c> 还是 <c>string</c> 无从判断）。
    /// 声明成 <c>Dictionary&lt;int, T&gt;</c> 时会报绑定失败并给出原因。
    /// </remarks>
    private static (object? Value, bool Ok) BindDictionary(
        Section section,
        Type dictionaryType,
        Type valueType,
        string path,
        List<string> failures,
        HashSet<string> used)
    {
        var keyType = dictionaryType.GetGenericArguments()[0];
        if (keyType != typeof(string))
        {
            failures.Add(
                $"{path} 的字典键类型 {keyType.Name} 不受支持：配置只能提供字符串键，请改用 Dictionary<string, T>。");
            return (null, false);
        }

        var dictionary = (System.Collections.IDictionary)Activator
            .CreateInstance(typeof(Dictionary<,>).MakeGenericType(keyType, valueType))!;

        foreach (var childName in section.ChildKeys())
        {
            var child = section.Child(childName);
            var childPath = $"{path}:{childName}";
            var (value, ok) = BindValue(child, valueType, childPath, failures, used);
            if (ok && value is not null)
            {
                dictionary[childName] = value;
            }
        }

        return dictionary.Count == 0 ? (null, false) : (dictionary, true);
    }

    private static (object? Value, bool Ok) BindCollection(
        Section section,
        Type collectionType,
        string path,
        List<string> failures)
    {
        var elementType = collectionType.IsArray
            ? collectionType.GetElementType()!
            : collectionType.GetGenericArguments()[0];

        var elements = new List<object?>();

        // 写法一：单个节点里的逗号分隔值。
        var scalar = section.Value;
        if (scalar is not null)
        {
            foreach (var part in scalar.Split(',', StringSplitOptions.TrimEntries
                | StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    elements.Add(ConfigurationValueConverter.Convert(part, elementType, path));
                }
                catch (InjectionException ex)
                {
                    failures.Add(ex.Message);
                }
            }
        }
        else
        {
            // 写法二：按下标组织的子节点。
            foreach (var childName in section.ChildKeys())
            {
                if (!int.TryParse(childName, out _))
                {
                    continue;
                }

                var (value, ok) = BindValue(section.Child(childName), elementType, $"{path}:{childName}", failures, []);
                if (ok)
                {
                    elements.Add(value);
                }
            }
        }

        if (elements.Count == 0)
        {
            return (null, false);
        }

        if (collectionType.IsArray)
        {
            var array = Array.CreateInstance(elementType, elements.Count);
            for (var i = 0; i < elements.Count; i++)
            {
                array.SetValue(elements[i], i);
            }

            return (array, true);
        }

        var listType = typeof(List<>).MakeGenericType(elementType);
        var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        foreach (var element in elements)
        {
            list.Add(element);
        }

        return (list, true);
    }

    private static ConstructorInfo? SelectBindingConstructor(Type type)
    {
        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            return null;
        }

        // 只有显式标了构造器绑定，或唯一构造器带参数时才走构造器路径。
        foreach (var constructor in constructors)
        {
            if (constructor.GetCustomAttribute<Attributes.ConstructorBindingAttribute>(inherit: true) is not null)
            {
                return constructor;
            }
        }

        if (type.GetCustomAttribute<Attributes.ConstructorBindingAttribute>(inherit: true) is not null)
        {
            return constructors.OrderByDescending(static c => c.GetParameters().Length).First();
        }

        var withParameters = constructors.Where(static c => c.GetParameters().Length > 0).ToArray();
        return withParameters.Length == 1 && constructors.Length == 1 ? withParameters[0] : null;
    }

    private static object? CreateInstance(Type type)
        => type.IsValueType
            ? Activator.CreateInstance(type)
            : type.GetConstructor(Type.EmptyTypes)?.Invoke(null);

    private static bool IsSimpleType(Type type)
        => type.IsPrimitive
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(TimeSpan)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(Uri)
            || type == typeof(Version);

    private static bool IsSupportedCollection(Type type, out Type? elementType)
    {
        if (ConfigurationValueConverter.TryGetCollectionElementType(type, out var resolved))
        {
            elementType = resolved;
            return true;
        }

        elementType = null;
        return false;
    }

    /// <summary>判断是否为受支持的字典形态，并取出值类型。</summary>
    /// <param name="type">目标类型。</param>
    /// <param name="valueType">值类型。</param>
    /// <returns>是受支持的字典返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 覆盖 <c>Dictionary&lt;string,V&gt;</c>、<c>IDictionary&lt;string,V&gt;</c> 与
    /// <c>IReadOnlyDictionary&lt;string,V&gt;</c>。绑定结果统一是 <see cref="Dictionary{TKey,TValue}"/>，
    /// 因此这三种声明都能直接赋值。
    /// </remarks>
    internal static bool IsSupportedDictionary(Type type, out Type valueType)
    {
        if (type.IsGenericType && type.GetGenericArguments().Length == 2)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>)
                || definition == typeof(IDictionary<,>)
                || definition == typeof(IReadOnlyDictionary<,>))
            {
                valueType = type.GetGenericArguments()[1];
                return true;
            }
        }

        valueType = null!;
        return false;
    }

    /// <summary>
    /// 判断目标类型能否由 <see cref="Bind"/> 按配置节绑定。
    /// </summary>
    /// <param name="targetType">目标类型。</param>
    /// <returns>可绑定返回 <see langword="true"/>。</returns>
    /// <remarks>供 <c>[Value]</c> 判断是否要绕过「文本 → 类型」转换，改走节绑定。</remarks>
    public static bool CanBind(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);

        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (IsSimpleType(underlying) || underlying == typeof(string) || underlying == typeof(object))
        {
            return false;
        }

        if (IsSupportedDictionary(underlying, out _) || IsSupportedCollection(underlying, out _))
        {
            return true;
        }

        // 实体：有可写成员，或声明了构造器绑定。
        return !underlying.IsAbstract
            && !underlying.IsInterface
            && (underlying.IsValueType
                || underlying.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0);
    }

    /// <summary>
    /// 以某一路径为根的配置片段，屏蔽「拼接前缀」的细节。
    /// </summary>
    /// <remarks>
    /// 同时记录绝对路径（用于读配置）与相对路径（用于和 <c>IConfigurationView.GetLeaves</c>
    /// 的结果比对），避免使用集合里的键格式与配置视图不一致。
    /// </remarks>
    private sealed class Section
    {
        private readonly IConfigurationView _view;
        private readonly string _rootPrefix;

        internal Section(IConfigurationView view, string prefix)
            : this(view, prefix, prefix)
        {
        }

        private Section(IConfigurationView view, string prefix, string rootPrefix)
        {
            _view = view;
            Prefix = prefix;
            _rootPrefix = rootPrefix;
        }

        /// <summary>绝对路径，用于读配置。</summary>
        public string Prefix { get; }

        /// <summary>相对绑定根的路径，用于「已使用键」集合。</summary>
        public string RelativePath
            => _rootPrefix.Length == 0
                ? Prefix
                : Prefix.Length <= _rootPrefix.Length
                    ? string.Empty
                    : Prefix[(_rootPrefix.Length + 1)..];

        public string? Value => _view.GetValue(Prefix);

        public Section Child(string name)
            => new(_view, Prefix.Length == 0 ? name : $"{Prefix}:{name}", _rootPrefix);

        public IReadOnlyList<string> ChildKeys() => _view.GetChildKeys(Prefix);

        public bool HasAnyValue() => Value is not null || ChildKeys().Count > 0;

        public IReadOnlyList<KeyValuePair<string, string?>> Leaves() => _view.GetLeaves(_rootPrefix);
    }
}
