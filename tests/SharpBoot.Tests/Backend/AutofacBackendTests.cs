using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Autofac;

namespace SharpBoot.Tests.Backend;

/// <summary>
/// 极简激活器：测试用，只支持工厂与无参构造器。
/// </summary>
internal sealed class StubActivator : IBeanActivator
{
    public int Activations { get; private set; }

    public object Activate(BeanRegistration registration, IActivationContext context)
    {
        Activations++;
        if (registration.Factory is not null)
        {
            return registration.Factory(context);
        }

        var constructor = registration.ImplementationType.GetConstructor(Type.EmptyTypes)
            ?? throw new InvalidOperationException($"{registration.ImplementationType} 没有无参构造器。");

        return constructor.Invoke(null);
    }
}

/// <summary>被注册的服务接口。</summary>
public interface IGreeter
{
    /// <summary>问候文本。</summary>
    string Greet();
}

/// <summary>实现一。</summary>
public sealed class EnglishGreeter : IGreeter
{
    /// <inheritdoc />
    public string Greet() => "hello";
}

/// <summary>实现二。</summary>
public sealed class ChineseGreeter : IGreeter
{
    /// <inheritdoc />
    public string Greet() => "你好";
}

/// <summary>实现三，带显式名称。</summary>
public sealed class NamedGreeter : IGreeter
{
    /// <inheritdoc />
    public string Greet() => "named";
}

/// <summary>可释放的组件，用于验证作用域释放。</summary>
public sealed class DisposableProbe : IDisposable
{
    /// <summary>是否已释放。</summary>
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}

/// <summary>
/// Autofac 后端行为规格：解析、命名、集合、生命周期、作用域与释放。
/// </summary>
public sealed class AutofacBackendTests
{
    private static (IContainer Container, AutofacContainerBackend Backend, StubActivator Activator) Build(
        params BeanRegistration[] registrations)
    {
        var activator = new StubActivator();
        var backend = new AutofacContainerBackend(activator);
        foreach (var registration in registrations)
        {
            backend.Register(registration);
        }

        return (backend.Build(), backend, activator);
    }

    private static BeanRegistration Service<T>(BeanLifetime lifetime = BeanLifetime.Singleton, string? name = null)
        => new()
        {
            ImplementationType = typeof(T),
            Services = name is null
                ? [ServiceKey.Of<T>(), ServiceKey.Of(typeof(IGreeter))]
                : [ServiceKey.Of(typeof(IGreeter), name)],
            Lifetime = lifetime,
        };

    [Fact]
    public void 后端元数据正确()
    {
        var backend = new AutofacContainerBackend(new StubActivator());

        Assert.Equal("Autofac", backend.Name);
        Assert.True(backend.SupportsOpenGenerics);
    }

    [Fact]
    public void 按类型解析单例()
    {
        var (container, _, _) = Build(Service<EnglishGreeter>());

        using (container)
        {
            var first = container.Resolve<EnglishGreeter>();
            var second = container.Resolve<EnglishGreeter>();

            Assert.Same(first, second);
            Assert.Equal("hello", container.Resolve<IGreeter>().Greet());
        }
    }

    [Fact]
    public void Prototype每次新建实例()
    {
        var (container, _, activator) = Build(Service<EnglishGreeter>(BeanLifetime.Prototype));

        using (container)
        {
            var first = container.Resolve<IGreeter>();
            var second = container.Resolve<IGreeter>();

            Assert.NotSame(first, second);
            Assert.Equal(2, activator.Activations);
        }
    }

    [Fact]
    public void 按名称解析()
    {
        var (container, _, _) = Build(
            Service<EnglishGreeter>(name: "en"),
            Service<ChineseGreeter>(name: "cn"));

        using (container)
        {
            Assert.Equal("hello", container.Resolve<IGreeter>("en").Greet());
            Assert.Equal("你好", container.Resolve<IGreeter>("cn").Greet());
        }
    }

    [Fact]
    public void 集合解析返回全部注册并保持顺序()
    {
        var (container, _, _) = Build(Service<EnglishGreeter>(), Service<ChineseGreeter>());

        using (container)
        {
            var all = container.ResolveAll<IGreeter>();

            Assert.Equal(2, all.Count);
            Assert.IsType<EnglishGreeter>(all[0]);
            Assert.IsType<ChineseGreeter>(all[1]);
        }
    }

    [Fact]
    public void IsRegistered只反映已登记的服务键()
    {
        var backend = new AutofacContainerBackend(new StubActivator());
        backend.Register(Service<EnglishGreeter>(name: "en"));

        Assert.True(backend.IsRegistered(ServiceKey.Of<IGreeter>("en")));
        Assert.False(backend.IsRegistered(ServiceKey.Of<IGreeter>()));
        Assert.False(backend.IsRegistered(ServiceKey.Of<IGreeter>("missing")));
    }

    [Fact]
    public void 作用域内Scoped实例共享_跨作用域不同()
    {
        var (container, _, _) = Build(Service<EnglishGreeter>(BeanLifetime.Scoped));

        using (container)
        {
            using var first = container.CreateScope();
            using var second = container.CreateScope();

            Assert.Same(first.Services.Resolve<IGreeter>(), first.Services.Resolve<IGreeter>());
            Assert.NotSame(first.Services.Resolve<IGreeter>(), second.Services.Resolve<IGreeter>());
        }
    }

    [Fact]
    public void 作用域释放会释放其托管的可释放组件()
    {
        var (container, _, _) = Build(new BeanRegistration
        {
            ImplementationType = typeof(DisposableProbe),
            Services = [ServiceKey.Of<DisposableProbe>()],
            Lifetime = BeanLifetime.Scoped,
        });

        using (container)
        {
            var scope = container.CreateScope();
            var probe = scope.Services.Resolve<DisposableProbe>();
            Assert.False(probe.Disposed);

            scope.Dispose();
            Assert.True(probe.Disposed);
        }
    }

    [Fact]
    public void 工厂注册优先于激活器()
    {
        var (container, _, activator) = Build(new BeanRegistration
        {
            ImplementationType = typeof(IGreeter),
            Services = [ServiceKey.Of<IGreeter>()],
            Factory = _ => new ChineseGreeter(),
        });

        using (container)
        {
            Assert.Equal("你好", container.Resolve<IGreeter>().Greet());
            Assert.Equal(0, activator.Activations);
        }
    }

    [Fact]
    public void 未注册的服务返回null或抛异常()
    {
        var (container, _, _) = Build(Service<EnglishGreeter>());

        using (container)
        {
            Assert.Null(container.ResolveOptional<ChineseGreeter>());
            Assert.ThrowsAny<Exception>(() => container.Resolve<ChineseGreeter>());
        }
    }

    [Fact]
    public void 构建后不允许继续登记()
    {
        var backend = new AutofacContainerBackend(new StubActivator());
        backend.Register(Service<EnglishGreeter>());
        using var container = backend.Build();

        Assert.Throws<ObjectDisposedException>(() => backend.Register(Service<ChineseGreeter>()));
    }

    [Fact]
    public void 激活上下文暴露实现类型与服务键()
    {
        IActivationContext? captured = null;
        var (container, _, _) = Build(new BeanRegistration
        {
            ImplementationType = typeof(IGreeter),
            Services = [ServiceKey.Of<IGreeter>("ctx")],
            Factory = context =>
            {
                captured = context;
                return new EnglishGreeter();
            },
        });

        using (container)
        {
            _ = container.Resolve<IGreeter>("ctx");
        }

        Assert.NotNull(captured);
        Assert.Equal(typeof(IGreeter), captured.ImplementationType);
        Assert.Equal(ServiceKey.Of<IGreeter>("ctx"), captured.RequestedService);
    }
}
