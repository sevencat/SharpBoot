using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.DryIoc;
using SharpBoot.Engine;
using SharpBoot.Host;
using SharpBoot.Tests.Backend;

namespace SharpBoot.Tests.Host;

/// <summary>被 DI 注册的服务接口。</summary>
public interface IGreeter
{
    /// <summary>问候。</summary>
    /// <returns>文本。</returns>
    string Greet();
}

/// <summary>无依赖实现。</summary>
public sealed class Greeter : IGreeter
{
    /// <inheritdoc />
    public string Greet() => "hello";
}

/// <summary>另一个实现，用于多注册。</summary>
public sealed class OtherGreeter : IGreeter
{
    /// <inheritdoc />
    public string Greet() => "other";
}

/// <summary>依赖 <see cref="IGreeter"/> 的实现，验证 ImplementationType 走构造器注入。</summary>
public sealed class GreeterConsumer
{
    /// <summary>创建实例。</summary>
    /// <param name="greeter">注入依赖。</param>
    public GreeterConsumer(IGreeter greeter) => Greeter = greeter;

    /// <summary>注入结果。</summary>
    public IGreeter Greeter { get; }
}

/// <summary>按作用域复用的服务。</summary>
public sealed class ScopedService
{
    /// <summary>实例标识。</summary>
    public Guid Id { get; } = Guid.NewGuid();
}

/// <summary>可释放的服务，用于验证作用域回收。</summary>
public sealed class DisposableService : IDisposable
{
    /// <summary>是否已被释放。</summary>
    public bool Disposed { get; private set; }

    /// <inheritdoc />
    public void Dispose() => Disposed = true;
}

/// <summary>开放泛型服务。</summary>
public interface IRepository<T>
{
    /// <summary>元素类型。</summary>
    Type ElementType { get; }
}

/// <summary>开放泛型实现。</summary>
public sealed class Repository<T> : IRepository<T>
{
    /// <inheritdoc />
    public Type ElementType => typeof(T);
}

/// <summary>构造参数由服务键提供的服务，模拟 <c>AddOpenApi()</c> 的注册形态。</summary>
public sealed class KeyedByName
{
    /// <summary>创建实例。</summary>
    /// <param name="name">由注册键提供的名称。</param>
    public KeyedByName([ServiceKey] string name) => Name = name;

    /// <summary>来自服务键的名称。</summary>
    public string Name { get; }
}

/// <summary>
/// <c>IServiceCollection</c> → SharpBoot 的桥接语义，两个后端各跑一遍。
/// </summary>
public sealed class HostBridgeTests
{
    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    private static SharpBootServiceProvider Build(
        string backend,
        Action<IServiceCollection> configure,
        Action<SharpBootBuilder>? engine = null)
    {
        var services = new ServiceCollection();
        configure(services);

        var builder = new SharpBootContainerBuilder(services).UseBackend(activator => backend == "DryIoc"
            ? new DryIocContainerBackend(activator)
            : new AutofacContainerBackend(activator));

        engine?.Invoke(builder.SharpBoot);

        // Build 的返回类型故意收窄成 SharpBootServiceProvider：使用方需要 Dispose。
        return (SharpBootServiceProvider)builder.Build();
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 单例多次解析返回同一实例(string backend)
    {
        using var provider = Build(backend, s => s.AddSingleton<IGreeter, Greeter>());

        var first = provider.GetRequiredService<IGreeter>();
        var second = provider.GetRequiredService<IGreeter>();

        Assert.Same(first, second);
        Assert.Equal("hello", first.Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 原型每次解析都是新实例(string backend)
    {
        using var provider = Build(backend, s => s.AddTransient<IGreeter, Greeter>());

        Assert.NotSame(provider.GetRequiredService<IGreeter>(), provider.GetRequiredService<IGreeter>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 作用域内共享且跨作用域不同(string backend)
    {
        using var provider = Build(backend, s => s.AddScoped<ScopedService>());
        var factory = provider.GetRequiredService<IServiceScopeFactory>();

        using var first = factory.CreateScope();
        using var second = factory.CreateScope();

        var a = first.ServiceProvider.GetRequiredService<ScopedService>();
        var b = first.ServiceProvider.GetRequiredService<ScopedService>();
        var c = second.ServiceProvider.GetRequiredService<ScopedService>();

        Assert.Same(a, b);
        Assert.NotSame(a, c);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 实例注册返回同一对象(string backend)
    {
        var instance = new Greeter();
        using var provider = Build(backend, s => s.AddSingleton<IGreeter>(instance));

        Assert.Same(instance, provider.GetRequiredService<IGreeter>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 工厂注册可使用服务提供者(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddSingleton<IGreeter, Greeter>();
                s.AddSingleton<GreeterConsumer>(sp => new GreeterConsumer(sp.GetRequiredService<IGreeter>()));
            });

        Assert.Equal("hello", provider.GetRequiredService<GreeterConsumer>().Greeter.Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 实现类型走构造器注入(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddSingleton<IGreeter, Greeter>();
                s.AddSingleton<GreeterConsumer>();
            });

        Assert.Equal("hello", provider.GetRequiredService<GreeterConsumer>().Greeter.Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 同类型多注册时集合返回全部(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddSingleton<IGreeter, Greeter>();
                s.AddSingleton<IGreeter, OtherGreeter>();
            });

        var all = provider.GetRequiredService<IEnumerable<IGreeter>>().ToArray();

        Assert.Equal(2, all.Length);
        Assert.Equal("hello", all[0].Greet());
        Assert.Equal("other", all[1].Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 同类型多注册时单个解析返回最后一个(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddSingleton<IGreeter, Greeter>();
                s.AddSingleton<IGreeter, OtherGreeter>();
            });

        // MS.DI 语义：多个注册时 GetService<T> 取最后注册的那个。
        Assert.Equal("other", provider.GetRequiredService<IGreeter>().Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 开放泛型可解析闭合类型(string backend)
    {
        using var provider = Build(backend, s => s.AddSingleton(typeof(IRepository<>), typeof(Repository<>)));

        var strings = provider.GetRequiredService<IRepository<string>>();
        var numbers = provider.GetRequiredService<IRepository<int>>();

        Assert.Equal(typeof(string), strings.ElementType);
        Assert.Equal(typeof(int), numbers.ElementType);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 未注册类型返回null而必填解析抛异常(string backend)
    {
        using var provider = Build(backend, s => s.AddSingleton<IGreeter, Greeter>());

        Assert.Null(provider.GetService<DisposableService>());

        var error = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<DisposableService>());
        Assert.Contains("没有为类型", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 集合在无注册时返回空而不是null(string backend)
    {
        using var provider = Build(backend, _ => { });

        var all = provider.GetService<IEnumerable<IGreeter>>();

        Assert.NotNull(all);
        Assert.Empty(all!);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 作用域释放回收可释放实例(string backend)
    {
        using var provider = Build(backend, s => s.AddScoped<DisposableService>());
        var factory = provider.GetRequiredService<IServiceScopeFactory>();

        var scope = factory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DisposableService>();

        Assert.False(service.Disposed);
        scope.Dispose();
        Assert.True(service.Disposed);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 能力查询接口可用(string backend)
    {
        using var provider = Build(backend, s => s.AddSingleton<IGreeter, Greeter>());

        Assert.Same(provider, provider.GetRequiredService<IServiceProvider>());
        Assert.IsAssignableFrom<IServiceProviderIsService>(provider);

        var isService = provider.GetRequiredService<IServiceProviderIsService>();
        Assert.True(isService.IsService(typeof(IGreeter)));
        Assert.True(isService.IsService(typeof(IEnumerable<IGreeter>)));
        Assert.False(isService.IsService(typeof(DisposableService)));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 带键注册按名称解析(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddKeyedSingleton<IGreeter, Greeter>("en");
                s.AddKeyedSingleton<IGreeter, OtherGreeter>("other");
            });

        Assert.Equal("hello", ((IGreeter)provider.GetRequiredKeyedService(typeof(IGreeter), "en")!).Greet());
        Assert.Equal("other", ((IGreeter)provider.GetRequiredKeyedService(typeof(IGreeter), "other")!).Greet());
        Assert.Null(provider.GetKeyedService(typeof(IGreeter), "missing"));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 带键实现类型用服务键构造(string backend)
    {
        // 真实症状：AddOpenApi() 以文档名为键注册 OpenApiDocumentService（构造参数带 [ServiceKey]），
        // 桥接层早先把「带键 + 实现类型」直接判成无法激活，导致 /openapi/v1.json 500。
        using var provider = Build(backend, s => s.AddKeyedSingleton<KeyedByName>("en"));

        var instance = (KeyedByName)provider.GetRequiredKeyedService(typeof(KeyedByName), "en")!;

        Assert.Equal("en", instance.Name);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 带键实现类型无服务键参数时照常构造(string backend)
    {
        using var provider = Build(
            backend,
            s =>
            {
                s.AddSingleton<IGreeter, Greeter>();
                s.AddKeyedSingleton<GreeterConsumer>("plain");
            });

        var instance = (GreeterConsumer)provider.GetRequiredKeyedService(typeof(GreeterConsumer), "plain")!;

        Assert.Equal("hello", instance.Greeter.Greet());
    }

    [Fact]
    public void 没有配置后端时给出可操作的错误()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGreeter, Greeter>();

        var error = Assert.Throws<InvalidOperationException>(
            () => new SharpBootContainerBuilder(services).Build());

        Assert.Contains("UseBackend", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 根提供者释放时执行单例销毁(string backend)
    {
        var provider = Build(backend, s => s.AddSingleton<DisposableService>());
        var service = provider.GetRequiredService<DisposableService>();

        Assert.False(service.Disposed);
        provider.Dispose();

        Assert.True(service.Disposed);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 工厂路径保留在实例上配置的后端与引擎设置(string backend)
    {
        // 这是 Generic Host / ASP.NET Core 的真实调用顺序：
        // 1) 先把配置写到工厂实例；2) 宿主收集完服务后调 CreateBuilder；3) 再调 CreateServiceProvider。
        var factory = new SharpBootContainerBuilder()
            .UseBackend(activator => backend == "DryIoc"
                ? new DryIocContainerBackend(activator)
                : new AutofacContainerBackend(activator))
            .Configure(engine => engine.UseProfiles("host-test"));

        var services = new ServiceCollection();
        services.AddSingleton<IGreeter, Greeter>();

        var containerBuilder = factory.CreateBuilder(services);

        // 派生构建器必须与原实例共享同一份引擎配置，否则后端会丢、
        // Build 会报「未指定容器后端」。
        Assert.Same(factory.SharpBoot, containerBuilder.SharpBoot);

        using var provider = (SharpBootServiceProvider)factory.CreateServiceProvider(containerBuilder);

        Assert.Equal("hello", provider.GetRequiredService<IGreeter>().Greet());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 同一构建器不能重复构建(string backend)
    {
        var builder = new SharpBootContainerBuilder(new ServiceCollection())
            .UseBackend(activator => backend == "DryIoc"
                ? new DryIocContainerBackend(activator)
                : new AutofacContainerBackend(activator));

        (builder.Build() as IDisposable)?.Dispose();

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }
}
