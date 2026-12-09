using System.Collections.Concurrent;
using System.Reflection;

namespace SharpBoot.Aop;

/// <summary>
/// 接口方法到实现方法的映射缓存。
/// </summary>
/// <remarks>
/// <para>
/// <c>DispatchProxy</c> 的 <c>Invoke</c> 拿到的是<strong>接口方法</strong>，
/// 而切面与日志真正关心的是实现方法（带具体特性、可反射参数名的那个）。
/// 两者不能靠名字简单对应：显式接口实现、继承来的实现、泛型闭合都会让
/// <c>Name</c> 相同而 <see cref="MethodInfo"/> 不同。
/// </para>
/// <para>
/// 用 <see cref="Type.GetInterfaceMap"/> 建立映射是唯一可靠的方式，
/// 且它本身开销可观，因此按 (接口, 实现类型) 缓存整张表。
/// </para>
/// </remarks>
internal sealed class InterfaceMethodMap
{
    private static readonly ConcurrentDictionary<(Type ServiceType, Type TargetType), InterfaceMethodMap> Cache = new();

    private readonly Dictionary<MethodInfo, MethodInfo> _targetMethods;

    private InterfaceMethodMap(Dictionary<MethodInfo, MethodInfo> targetMethods)
    {
        _targetMethods = targetMethods;
    }

    /// <summary>取得（并缓存）指定接口在实现类型上的方法映射。</summary>
    /// <param name="serviceType">服务接口类型。</param>
    /// <param name="targetType">实现类型。</param>
    /// <returns>映射。</returns>
    /// <exception cref="ArgumentException">实现类型未实现该接口。</exception>
    internal static InterfaceMethodMap For(Type serviceType, Type targetType)
        => Cache.GetOrAdd((serviceType, targetType), static key => Build(key.ServiceType, key.TargetType));

    /// <summary>
    /// 取得接口方法对应的实现方法；找不到时返回接口方法本身（例如默认接口实现）。
    /// </summary>
    /// <param name="interfaceMethod">接口方法。</param>
    /// <returns>实现方法。</returns>
    internal MethodInfo GetImplementation(MethodInfo interfaceMethod)
        => _targetMethods.TryGetValue(interfaceMethod, out var implementation)
            ? implementation
            : interfaceMethod;

    private static InterfaceMethodMap Build(Type serviceType, Type targetType)
    {
        var targetMethods = new Dictionary<MethodInfo, MethodInfo>();

        if (!serviceType.IsInterface || !serviceType.IsAssignableFrom(targetType))
        {
            return new InterfaceMethodMap(targetMethods);
        }

        InterfaceMapping mapping;
        try
        {
            mapping = targetType.GetInterfaceMap(serviceType);
        }
        catch (ArgumentException)
        {
            // 某些动态类型不接受 GetInterfaceMap；此时映射为空，调用方退回接口方法。
            return new InterfaceMethodMap(targetMethods);
        }

        for (var i = 0; i < mapping.InterfaceMethods.Length; i++)
        {
            var implementation = mapping.TargetMethods[i];
            if (implementation is not null)
            {
                targetMethods[mapping.InterfaceMethods[i]] = implementation;
            }
        }

        return new InterfaceMethodMap(targetMethods);
    }
}
