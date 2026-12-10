using SharpBoot.Abstractions;
using SharpBoot.Autofac;
using SharpBoot.DryIoc;
using SharpBoot.Engine;

namespace SharpBoot.Tests;

/// <summary>
/// 开放泛型注册必须覆盖它的闭合形态。
/// </summary>
/// <remarks>
/// <para>
/// 两个后端的行为必须一致：一次 <c>IRepository&lt;&gt;</c> 的开放泛型注册，
/// 让构造器里的 <c>IRepository&lt;Foo&gt;</c> 可注入。Autofac 后端直接问 Autofac
/// （<c>TryResolve(IEnumerable&lt;T&gt;)</c>）所以天然成立；
/// DryIoc 后端靠自建索引回答「有没有注册」，索引若只按精确类型查，
/// 闭合形态就会被判成「未注册」，激活器连容器都不问就抛 InjectionException
/// （真实症状：<c>[Service]</c> 组件注入 <c>ILogger&lt;T&gt;</c> 启动即失败）。
/// </para>
/// <para>
/// 反向断言同样重要：没有任何注册的闭合泛型必须仍然解析不到，
/// 不能为了修这个问题把「未注册」也一并放宽。
/// </para>
/// </remarks>
public sealed class OpenGenericTests
{
    [Fact]
    public void DryIoc后端可按闭合形态注入开放泛型注册()
    {
        using var app = Build(a => new DryIocContainerBackend(a));

        var consumer = app.Resolve<ClosedGenericConsumer>();

        Assert.NotNull(consumer.Repository);
    }

    [Fact]
    public void Autofac后端可按闭合形态注入开放泛型注册()
    {
        using var app = Build(a => new AutofacContainerBackend(a));

        var consumer = app.Resolve<ClosedGenericConsumer>();

        Assert.NotNull(consumer.Repository);
    }

    /// <summary>闭合状态与开放泛型注册指向同一份单例缓存（不是每次都新建）。</summary>
    [Fact]
    public void 闭合形态与开放注册共享单例()
    {
        using var app = Build(a => new DryIocContainerBackend(a));

        var first = app.Resolve<ClosedGenericConsumer>();
        var second = app.Resolve<ClosedGenericConsumer>();

        Assert.Same(first.Repository, second.Repository);
    }

    /// <summary>完全没有注册的泛型服务仍然解析不到（开放泛型只覆盖自己那个接口）。</summary>
    [Fact]
    public void 未注册的闭合泛型仍然解析不到()
    {
        using var app = Build(a => new DryIocContainerBackend(a));

        Assert.Null(app.Container.ResolveOptional(ServiceKey.Of(typeof(ICache<Order>))));
        Assert.False(app.Container.IsRegistered(ServiceKey.Of(typeof(ICache<Order>))));
        Assert.Equal(0, app.Container.CountRegistrations(typeof(ICache<Order>)));
        Assert.Equal(0, app.Container.CountRegistrations(typeof(ICache<>)));
    }

    /// <summary>已登记的闭合形态：计数与 IsRegistered 都必须能看到。</summary>
    [Fact]
    public void 已覆盖的闭合泛型计数为一()
    {
        using var app = Build(a => new DryIocContainerBackend(a));

        var key = ServiceKey.Of(typeof(IRepository<Order>));

        Assert.True(app.Container.IsRegistered(key));
        Assert.Equal(1, app.Container.CountRegistrations(typeof(IRepository<Order>)));
    }

    /// <summary>构造一个只含「开放泛型 + 消费方」的最小容器，不扫描程序集。</summary>
    /// <param name="factory">容器后端工厂，参数是引擎提供的激活器。</param>
    /// <returns>应用实例。</returns>
    private static SharpBootApplication Build(Func<IBeanActivator, IContainerBackend> factory)
        => new SharpBootBuilder()
            .AddModule(new OpenGenericModule())
            .AllowEmptyScan()
            .UseBackend(factory)
            .Build();

    private sealed class OpenGenericModule : IocModule
    {
        public override void Configure(IRegistrationContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            context.Add(new BeanRegistration
            {
                ImplementationType = typeof(InMemoryRepository<>),
                Services = [ServiceKey.Of(typeof(IRepository<>))],
                IsOpenGeneric = true,
                DiagnosticName = "InMemoryRepository<>",
            });

            context.Add(new BeanRegistration
            {
                ImplementationType = typeof(ClosedGenericConsumer),
                Services = [ServiceKey.Of(typeof(ClosedGenericConsumer))],
                DiagnosticName = "ClosedGenericConsumer",
            });
        }
    }

    public interface IRepository<T>
    {
    }

    /// <summary>没有任何注册的泛型服务，用来验证「未注册」没有被一并放宽。</summary>
    public interface ICache<T>
    {
    }

    public sealed class InMemoryRepository<T> : IRepository<T>
    {
    }

    public sealed class ClosedGenericConsumer
    {
        public ClosedGenericConsumer(IRepository<Order> repository) => Repository = repository;

        public IRepository<Order> Repository { get; }
    }

    public sealed class Order
    {
    }
}
