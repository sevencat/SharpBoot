using SharpBoot.Abstractions;

// namespace 是 SharpBoot.DryIoc，会遮蔽根级的 DryIoc 命名空间，
// 因此凡是要用 DryIoc 的类型都必须靠这个 using 显式导入。
using DryIoc;

namespace SharpBoot.DryIoc;

/// <summary>
/// Scoped 服务的根容器拦截：从根容器解析 Scoped 时给出可操作的消息。
/// </summary>
/// <remarks>
/// <para>
/// DryIoc 本身就会拒绝从根容器解析 Scoped（抛 <c>Error.NoCurrentScope</c>），
/// 但它对 <c>IfUnresolved.ReturnDefault</c>（对应 <c>ResolveOptional</c>）不会抛，
/// 而是静默返回 <see langword="null"/>。注入路径大量使用 <c>ResolveOptional</c>，
/// 于是「单例里注入 Scoped」会退化成「注入 null」，比报错更难排查。
/// </para>
/// <para>
/// 因此这里前置拦截，让两个后端与两条路径（Resolve / ResolveOptional）的行为一致。
/// </para>
/// </remarks>
internal static class DryIocScopedGuard
{
    /// <summary>
    /// 若目标类型是 Scoped 且当前没有作用域，抛出 <see cref="InjectionException"/>。
    /// </summary>
    /// <param name="context">当前解析上下文。</param>
    /// <param name="serviceType">要解析的服务类型。</param>
    /// <param name="index">注册索引。</param>
    /// <exception cref="InjectionException">从根容器解析 Scoped 服务。</exception>
    internal static void ThrowIfRootScoped(
        IResolverContext context,
        Type serviceType,
        DryIocRegistryIndex index)
    {
        if (context.CurrentScope is not null || !index.IsScoped(serviceType))
        {
            return;
        }

        throw new InjectionException(
            $"{serviceType.Name} 是 Scoped 服务，必须从 IServiceScope 解析，不能从根容器解析。"
            + "请用 container.CreateScope() 取得作用域后再解析"
            + "（Web 场景下每个请求就是一个作用域，使用 AddScoped 注册即可）。"
            + "把 Scoped 服务注入到单例同样会触发本错误——那会把它的生命周期错误地延长到整个应用。");
    }
}
