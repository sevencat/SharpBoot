using SharpBoot.Abstractions;
using SharpBoot.Containers;

namespace SharpBoot.Tests.Backend;

/// <summary>
/// 后端一致性测试的共享用例集。
/// </summary>
/// <remarks>
/// <para>
/// 同一套断言必须对每个后端都成立——这是「后端可替换」唯一可信的验证方式。
/// 用 <see cref="TheoryAttribute"/> 而不是复制两份测试：复制会随时间漂移，
/// 而后端差异恰恰是最容易在复制品里被悄悄改掉的地方。
/// </para>
/// <para>
/// 只用一个极简激活器，不让引擎参与：这里验证的是容器后端本身的行为，
/// 注入与生命周期属于引擎职责，另有专门测试。
/// </para>
/// </remarks>
public sealed class BackendParityTests
{
    private static IContainerBackend CreateBackend(string name)
    {
        var activator = new StubActivator();

        return name switch
        {
            "SharpBoot" => new SharpBootContainerBackend(activator),
            _ => throw new ArgumentException($"未知后端 {name}", nameof(name)),
        };
    }

    private static BeanRegistration Service<T>(
        BeanLifetime lifetime = BeanLifetime.Singleton,
        string? name = null)
        => new()
        {
            ImplementationType = typeof(T),
            Services = name is null
                ? [ServiceKey.Of<T>(), ServiceKey.Of(typeof(IGreeter))]
                : [ServiceKey.Of(typeof(IGreeter), name)],
            Lifetime = lifetime,
        };

    [Fact]
    public void 后端报告自己的名称()
    {
        var backend = CreateBackend("SharpBoot");
        Assert.Equal("SharpBoot", backend.Name);
        Assert.True(backend.SupportsOpenGenerics);
    }

    [Fact]
    public void 单例在多次解析时保持同一实例()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());

        using var container = backend.Build();
        Assert.Same(container.Resolve<IGreeter>(), container.Resolve<IGreeter>());
        Assert.Same(container.Resolve<EnglishGreeter>(), container.Resolve<IGreeter>());
    }

    [Fact]
    public void 原型每次新建实例()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>(BeanLifetime.Prototype));

        using var container = backend.Build();
        Assert.NotSame(container.Resolve<IGreeter>(), container.Resolve<IGreeter>());
    }

    [Fact]
    public void 按名称解析()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>(name: "en"));
        backend.Register(Service<ChineseGreeter>(name: "cn"));

        using var container = backend.Build();
        Assert.Equal("hello", container.Resolve<IGreeter>("en").Greet());
        Assert.Equal("你好", container.Resolve<IGreeter>("cn").Greet());
    }

    [Fact]
    public void 集合解析返回全部注册()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());
        backend.Register(Service<ChineseGreeter>());

        using var container = backend.Build();
        var all = container.ResolveAll<IGreeter>();

        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void 集合解析只收无名注册()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());
        backend.Register(Service<ChineseGreeter>(name: "cn"));

        using var container = backend.Build();
        var all = container.ResolveAll<IGreeter>();

        Assert.Single(all);
        Assert.IsType<EnglishGreeter>(all[0]);

        // 直接解析 IEnumerable<T> 也必须与 ResolveAll 一致，且是同一个单例。
        var viaEnumerable = ((IEnumerable<IGreeter>)container.Resolve(ServiceKey.Of<IEnumerable<IGreeter>>())).ToArray();
        Assert.Single(viaEnumerable);
        Assert.Same(all[0], viaEnumerable[0]);
    }

    [Fact]
    public void 只按名称解析不限定类型()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>(name: "en"));

        using var container = backend.Build();
        var byName = container.ResolveOptionalByName("en");

        Assert.NotNull(byName);
        Assert.Equal("hello", ((IGreeter)byName!).Greet());
        Assert.Null(container.ResolveOptionalByName("missing"));
    }

    [Fact]
    public void IsRegistered只反映已登记的服务()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>(name: "en"));

        Assert.True(backend.IsRegistered(ServiceKey.Of<IGreeter>("en")));
        Assert.False(backend.IsRegistered(ServiceKey.Of<IGreeter>()));
        Assert.False(backend.IsRegistered(ServiceKey.Of<IGreeter>("missing")));
    }

    [Fact]
    public void CountRegistrations按注册条数统计()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());
        backend.Register(Service<ChineseGreeter>());
        backend.Register(Service<ChineseGreeter>(name: "cn"));

        // 第三条只有名称键，不计入无名注册数量。
        Assert.Equal(2, backend.CountRegistrations(typeof(IGreeter)));
        Assert.Equal(0, backend.CountRegistrations(typeof(IDisposable)));
    }

    [Fact]
    public void 作用域内Scoped实例共享_跨作用域不同()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>(BeanLifetime.Scoped));

        using var container = backend.Build();
        using var first = container.CreateScope();
        using var second = container.CreateScope();

        Assert.Same(first.Services.Resolve<IGreeter>(), first.Services.Resolve<IGreeter>());
        Assert.NotSame(first.Services.Resolve<IGreeter>(), second.Services.Resolve<IGreeter>());
    }

    [Fact]
    public void 作用域释放会释放其托管的可释放组件()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(new BeanRegistration
        {
            ImplementationType = typeof(DisposableProbe),
            Services = [ServiceKey.Of<DisposableProbe>()],
            Lifetime = BeanLifetime.Scoped,
        });

        using var container = backend.Build();
        var scope = container.CreateScope();
        var probe = scope.Services.Resolve<DisposableProbe>();

        Assert.False(probe.Disposed);
        scope.Dispose();
        Assert.True(probe.Disposed);
    }

    [Fact]
    public void 工厂注册优先于激活器()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(new BeanRegistration
        {
            ImplementationType = typeof(IGreeter),
            Services = [ServiceKey.Of<IGreeter>()],
            Factory = _ => new ChineseGreeter(),
        });

        using var container = backend.Build();
        Assert.Equal("你好", container.Resolve<IGreeter>().Greet());
    }

    [Fact]
    public void 未注册的服务返回null或抛异常()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());

        using var container = backend.Build();

        Assert.Null(container.ResolveOptional<ChineseGreeter>());
        Assert.ThrowsAny<Exception>(() => container.Resolve<ChineseGreeter>());
    }

    [Fact]
    public void 构建后不允许继续登记()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());
        using var container = backend.Build();

        Assert.Throws<ObjectDisposedException>(() => backend.Register(Service<ChineseGreeter>()));
    }

    [Fact]
    public void 激活上下文暴露实现类型与服务键()
    {
        IActivationContext? captured = null;
        var backend = CreateBackend("SharpBoot");
        backend.Register(new BeanRegistration
        {
            ImplementationType = typeof(IGreeter),
            Services = [ServiceKey.Of<IGreeter>("ctx")],
            Factory = context =>
            {
                captured = context;
                return new EnglishGreeter();
            },
        });

        using var container = backend.Build();
        _ = container.Resolve<IGreeter>("ctx");

        Assert.NotNull(captured);
        Assert.Equal(typeof(IGreeter), captured.ImplementationType);
        Assert.Equal(ServiceKey.Of<IGreeter>("ctx"), captured.RequestedService);
    }

    [Fact]
    public void 激活上下文可解析其它服务()
    {
        var backend = CreateBackend("SharpBoot");
        backend.Register(Service<EnglishGreeter>());
        backend.Register(new BeanRegistration
        {
            ImplementationType = typeof(IGreeter),
            Services = [ServiceKey.Of<IGreeter>("composed")],
            Factory = context =>
            {
                // 两条后端都必须能通过 IActivationContext 解析到已注册的服务。
                var dependency = context.Resolve(ServiceKey.Of<IGreeter>());
                Assert.IsType<EnglishGreeter>(dependency);
                return new ChineseGreeter();
            },
        });

        using var container = backend.Build();
        Assert.Equal("你好", container.Resolve<IGreeter>("composed").Greet());
    }
}
