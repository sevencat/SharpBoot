using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.DryIoc;

namespace SharpBoot.Tests.Backend;

/// <summary>
/// 后端 fixture：把「怎么造一个后端」集中到一处，
/// 让同一套用例可以用 <see cref="MemberDataAttribute"/> 对每个后端各跑一遍。
/// </summary>
/// <remarks>
/// <para>
/// 用数据驱动而不是抽象基类：xUnit 的类级 fixture 只能创建一次，
/// 而每个用例都需要全新的容器；数据驱动天然做到「每行数据一个独立实例」。
/// </para>
/// <para>
/// <see cref="Name"/> 同时用作诊断输出与测试显示名，因此必须稳定。
/// </para>
/// </remarks>
public sealed class BackendFixture
{
    private BackendFixture(string name, Func<IBeanActivator, IContainerBackend> factory)
    {
        Name = name;
        Factory = factory;
    }

    /// <summary>后端名称。</summary>
    public string Name { get; }

    /// <summary>后端工厂。</summary>
    public Func<IBeanActivator, IContainerBackend> Factory { get; }

    /// <summary>创建空白后端。</summary>
    /// <param name="activator">实例创建器。</param>
    /// <returns>后端。</returns>
    public IContainerBackend CreateBackend(IBeanActivator activator) => Factory(activator);

    /// <summary>返回便于日志使用的文本。</summary>
    /// <returns>后端名称。</returns>
    public override string ToString() => Name;

    /// <summary>
    /// 全部已实现的后端。新增后端时只在这里加一行，
    /// 所有数据驱动的用例会自动覆盖它。
    /// </summary>
    public static IReadOnlyList<BackendFixture> All { get; } =
    [
        new("Autofac", activator => new AutofacContainerBackend(activator)),
        new("DryIoc", activator => new DryIocContainerBackend(activator)),
    ];

    /// <summary>xUnit 的 <see cref="MemberDataAttribute"/> 数据源。</summary>
    public static IEnumerable<object[]> Names => All.Select(static fixture => new object[] { fixture.Name });

    /// <summary>按名称取得 fixture。</summary>
    /// <param name="name">后端名称。</param>
    /// <returns>fixture。</returns>
    public static BackendFixture Get(string name)
        => All.FirstOrDefault(fixture => fixture.Name == name)
            ?? throw new ArgumentException($"未知后端 {name}", nameof(name));
}
