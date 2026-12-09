namespace SharpBoot.Abstractions;

/// <summary>
/// 服务作用域，负责承载 <see cref="BeanLifetime.Scoped"/> 实例并在释放时回收其托管资源。
/// </summary>
public interface IServiceScope : IDisposable, IAsyncDisposable
{
    /// <summary>本作用域内的解析入口。</summary>
    IContainer Services { get; }
}
