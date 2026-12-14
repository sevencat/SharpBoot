using SharpBoot.Abstractions;

namespace SharpBoot.Containers;

/// <summary>
/// 实例创建的静态入口：缓存与容器都不持有创建委托，避免每次解析分配闭包。
/// </summary>
/// <remarks>
/// <para>
/// 成因：原先 <c>GetOrAdd(key, () =&gt; Create(...))</c> 的写法每次调用都会在堆上生成一个
/// 捕获 <c>this</c> / 注册 / 闭合类型的闭包对象（实测 40 B/次）。解析在热路径上，
/// 单例缓存命中本应零分配，因此改为「缓存调用本类的静态方法、参数走栈」。
/// </para>
/// <para>
/// 本类不做任何缓存决策，只负责「怎么造一个实例」，因此可以被两个缓存与原型路径共用。
/// </para>
/// </remarks>
internal static class InstanceFactory
{
    /// <summary>创建一个实例。</summary>
    /// <param name="shared">容器共享状态（注册表与激活器）。</param>
    /// <param name="owner">发起解析的容器视图。</param>
    /// <param name="view">该视图对应的作用域包装；根容器为 <see langword="null"/>。</param>
    /// <param name="registration">注册声明。</param>
    /// <param name="closedType">闭合后的实现类型。</param>
    /// <returns>新实例。</returns>
    /// <exception cref="InvalidOperationException">工厂返回 <see langword="null"/>。</exception>
    internal static object Create(
        ContainerSharedState shared,
        BeanContainer owner,
        IServiceScope? view,
        BeanRegistration registration,
        Type closedType)
    {
        object? instance;

        if (registration.IsOpenGeneric)
        {
            // 开放泛型在解析时才闭合，拿不到扫描期元数据，因此只能做构造器注入。
            instance = OpenGenericFactory.Create(closedType, owner);
        }
        else
        {
            var context = new ContainerActivationContext(owner, view, registration, closedType);
            instance = registration.Factory is not null
                ? registration.Factory(context)
                : shared.Activator.Activate(registration, context);
        }

        return instance ?? throw new InvalidOperationException(
            $"{registration} 的创建结果为 null，容器不允许注册 null 实例。");
    }
}
