namespace SharpBoot.DryIoc;

/// <summary>
/// 内部实例槽：把「按注册序号取某个服务实例」这件事挂在一个私有包装类型上。
/// </summary>
/// <typeparam name="TService">被包装的服务类型。</typeparam>
/// <remarks>
/// <para>
/// DryIoc 的 <c>IEnumerable&lt;T&gt;</c> 包装器会收集**该服务类型下的全部注册**（含带 key 的），
/// 因此任何「辅助 key」都会污染框架自身的集合解析——真实症状是
/// <c>IOptions&lt;T&gt;</c> 的配置器被收集两次、约束被重复注册而抛
/// <c>An item with the same key has already been added</c>。
/// </para>
/// <para>
/// 把辅助 key 挂到本包装类型上后，<c>IEnumerable&lt;TService&gt;</c> 只看得到真实注册，
/// 而框架的 <c>ResolveAll</c> 仍能按注册序号精确取到每一个实例。
/// </para>
/// </remarks>
internal sealed class InstanceSlot<TService>
{
}
