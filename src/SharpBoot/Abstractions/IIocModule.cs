namespace SharpBoot.Abstractions;

/// <summary>
/// 模块的最小识别面。只引用门面包的类库可实现该接口来标记自身为 SharpBoot 模块，
/// 而不必依赖任何容器后端。
/// </summary>
public interface IIocModule
{
}
