using SharpBoot.Attributes;

namespace SharpBoot.Benchmarks;

/// <summary>
/// 基准用的服务契约：一条 3 层依赖链 + 若干平级实现，覆盖构造器注入与集合解析。
/// </summary>
public interface ILeaf
{
    string Id { get; }
}

public interface IMiddle
{
    ILeaf Leaf { get; }

    string Describe();
}

public interface IRoot
{
    IMiddle Middle { get; }

    string Run();
}

public interface IPlugin
{
    string Name { get; }
}

/// <summary>最底层，无依赖。</summary>
[Component]
public sealed class Leaf : ILeaf
{
    public string Id => "leaf";
}

/// <summary>中间层，依赖 <see cref="ILeaf"/>。</summary>
[Component]
public sealed class Middle(ILeaf leaf) : IMiddle
{
    public ILeaf Leaf { get; } = leaf;

    public string Describe() => "middle(" + Leaf.Id + ")";
}

/// <summary>顶层，依赖 <see cref="IMiddle"/>。</summary>
[Component]
public sealed class Root(IMiddle middle) : IRoot
{
    public IMiddle Middle { get; } = middle;

    public string Run() => "root(" + Middle.Describe() + ")";
}

/// <summary>三个插件实现，用于集合解析基准。</summary>
[Component]
public sealed class PluginA : IPlugin
{
    public string Name => "a";
}

[Component]
public sealed class PluginB : IPlugin
{
    public string Name => "b";
}

[Component]
public sealed class PluginC : IPlugin
{
    public string Name => "c";
}

/// <summary>每作用域一个实例，用于 Scoped 基准。</summary>
[Component]
[Scope(Abstractions.BeanLifetime.Scoped)]
public sealed class ScopedUnit : IDisposable
{
    public static int DisposedCount;

    public Guid Id { get; } = Guid.NewGuid();

    public void Dispose() => Interlocked.Increment(ref DisposedCount);
}

/// <summary>每次解析都新建，用于 Prototype 基准。</summary>
[Component]
[Scope(Abstractions.BeanLifetime.Prototype)]
public sealed class PrototypeUnit
{
    public Guid Id { get; } = Guid.NewGuid();
}
