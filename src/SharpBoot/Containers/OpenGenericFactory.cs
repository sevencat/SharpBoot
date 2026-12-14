using System.Reflection;
using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 开放泛型的闭合构造：按「可解析参数最多」选择构造器，再做参数注入。
/// </summary>
/// <remarks>
/// <para>
/// 开放泛型在解析时才闭合，此时没有扫描期的 <c>ComponentDescriptor</c>，因此不走
/// <see cref="IBeanActivator"/>：属性注入、AOP 与生命周期回调都不生效。
/// 这一点与两个第三方后端一致，诊断码为 <c>SB1070</c>。
/// </para>
/// <para>
/// 构造器选择规则对齐 <c>ActivatorUtilities</c>：按可解析参数个数降序，并列时取参数较少者。
/// </para>
/// </remarks>
internal static class OpenGenericFactory
{
    /// <summary>创建闭合泛型的实例。</summary>
    /// <param name="implementationType">已闭合的实现类型。</param>
    /// <param name="container">用于解析构造参数的容器。</param>
    /// <returns>实例。</returns>
    /// <exception cref="InjectionException">没有公开构造器。</exception>
    internal static object Create(Type implementationType, BeanContainer container)
    {
        var constructor = SelectConstructor(implementationType, container);
        var parameters = constructor.GetParameters();
        var arguments = new object?[parameters.Length];

        for (var i = 0; i < parameters.Length; i++)
        {
            arguments[i] = ResolveArgument(parameters[i].ParameterType, container);
        }

        return constructor.Invoke(arguments);
    }

    private static ConstructorInfo SelectConstructor(Type type, BeanContainer container)
    {
        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (constructors.Length == 0)
        {
            throw new InjectionException(
                $"{type.FullName} 没有公开构造器，无法由容器创建。");
        }

        ConstructorInfo? best = null;
        var bestScore = -1;

        foreach (var constructor in constructors)
        {
            var parameters = constructor.GetParameters();
            var resolvable = 0;
            foreach (var parameter in parameters)
            {
                if (CanResolve(parameter.ParameterType, container))
                {
                    resolvable++;
                }
            }

            // 可解析参数多者优先；相同则参数少者优先（更保守）。
            if (resolvable > bestScore
                || (resolvable == bestScore && best is not null
                    && parameters.Length < best.GetParameters().Length))
            {
                best = constructor;
                bestScore = resolvable;
            }
        }

        return best!;
    }

    private static bool CanResolve(Type type, BeanContainer container)
    {
        if (container.IsRegistered(ServiceKey.Of(type)))
        {
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return true;
        }

        // 引用类型与可空值类型允许传默认值。
        return !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
    }

    private static object? ResolveArgument(Type type, BeanContainer container)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            var elementType = type.GetGenericArguments()[0];
            var elements = container.ResolveAll(elementType);
            var array = Array.CreateInstance(elementType, elements.Count);
            for (var i = 0; i < elements.Count; i++)
            {
                array.SetValue(elements[i], i);
            }

            return array;
        }

        var instance = container.ResolveOptional(ServiceKey.Of(type));
        if (instance is not null)
        {
            return instance;
        }

        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}
