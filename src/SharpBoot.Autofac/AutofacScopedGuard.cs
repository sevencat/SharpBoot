using Autofac;
using SharpBoot.Abstractions;

namespace SharpBoot.Autofac;

/// <summary>
/// Scoped 服务的根容器拦截：从根容器解析 Scoped 时明确失败，而不是静默退化。
/// </summary>
/// <remarks>
/// <para>
/// Autofac 把根容器也当成一个作用域，因此 <c>root.Resolve&lt;ScopedBean&gt;()</c> 会成功并返回一个
/// 永久实例。这正是「scoped 被单例捕获」的经典来源：单例里注入 Scoped 依赖时不报错，
/// 而是让 DbContext 之类的对象被所有请求共用。
/// </para>
/// <para>
/// 因此这里把「从根容器解析 Scoped」变成显式错误，与 DryIoc 的 <c>NoCurrentScope</c> 对齐。
/// 判定依据是本框架创建的子作用域会带上专用 tag：没有该 tag 的 <see cref="ILifetimeScope"/>
/// 一律视为根容器。
/// </para>
/// </remarks>
internal static class AutofacScopedGuard
{
    /// <summary>本框架创建的子作用域所使用的 tag。</summary>
    internal const string ScopeTag = "SharpBoot.Scope";

    /// <summary>
    /// 若目标类型是 Scoped 且当前处于根容器，抛出 <see cref="InjectionException"/>。
    /// </summary>
    /// <param name="scope">当前生命周期作用域。</param>
    /// <param name="serviceType">要解析的服务类型。</param>
    /// <param name="scopedTypes">已登记的 Scoped 服务类型集合；为 <see langword="null"/> 时不做拦截。</param>
    /// <exception cref="InjectionException">从根容器解析 Scoped 服务。</exception>
    internal static void ThrowIfRootScoped(
        ILifetimeScope scope,
        Type serviceType,
        IReadOnlySet<Type>? scopedTypes)
    {
        if (scopedTypes is null || scopedTypes.Count == 0 || !scopedTypes.Contains(serviceType))
        {
            return;
        }

        if (IsScopedContext(scope))
        {
            return;
        }

        throw new InjectionException(
            $"{serviceType.Name} 是 Scoped 服务，必须从 IServiceScope 解析，不能从根容器解析。"
            + "请用 container.CreateScope() 取得作用域后再解析"
            + "（Web 场景下每个请求就是一个作用域，使用 AddScoped 注册即可）。"
            + "把 Scoped 服务注入到单例同样会触发本错误——那会把它的生命周期错误地延长到整个应用。");
    }

    /// <summary>判断该作用域是否为本框架创建的子作用域。</summary>
    /// <param name="scope">生命周期作用域。</param>
    /// <returns>子作用域返回 <see langword="true"/>。</returns>
    private static bool IsScopedContext(ILifetimeScope scope)
        => scope.Tag is string tag && string.Equals(tag, ScopeTag, StringComparison.Ordinal);
}
