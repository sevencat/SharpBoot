using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Host;
using SharpBoot.Tests.Backend;

namespace SharpBoot.Tests.Host;

/// <summary>旧代码里用 MS.DI 注册的服务。</summary>
public interface ILegacyClock
{
    /// <summary>当前时间。</summary>
    DateTime Now { get; }
}

/// <summary>旧服务的实现。</summary>
public sealed class LegacyClock : ILegacyClock
{
    /// <inheritdoc />
    public DateTime Now => new(2026, 1, 1);
}

/// <summary>旧代码里的作用域服务。</summary>
public sealed class LegacyUnitOfWork
{
}

/// <summary>
/// 存量 <see cref="IServiceCollection"/> 注册导入 SharpBoot 的规格。
/// </summary>
public sealed class ServiceCollectionImportTests
{
    public static IEnumerable<object[]> Backends => BackendFixture.Names;

    [Theory]
    [MemberData(nameof(Backends))]
    public void 导入后可按类型解析(string backend)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyClock, LegacyClock>();

        using var app = new SharpBootBuilder()
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .ImportServiceCollection(services)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

        Assert.IsType<LegacyClock>(app.Resolve<ILegacyClock>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 导入保留生命周期语义(string backend)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyClock, LegacyClock>();
        services.AddScoped<LegacyUnitOfWork>();
        services.AddTransient<ServiceDependency>();

        using var app = new SharpBootBuilder()
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .ImportServiceCollection(services)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

        // 单例
        Assert.Same(app.Resolve<ILegacyClock>(), app.Resolve<ILegacyClock>());

        // 原型
        Assert.NotSame(app.Resolve<ServiceDependency>(), app.Resolve<ServiceDependency>());

        // 作用域
        using var first = app.Container.CreateScope();
        using var second = app.Container.CreateScope();
        Assert.Same(first.Services.Resolve<LegacyUnitOfWork>(), first.Services.Resolve<LegacyUnitOfWork>());
        Assert.NotSame(first.Services.Resolve<LegacyUnitOfWork>(), second.Services.Resolve<LegacyUnitOfWork>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 导入的工厂可使用服务提供者(string backend)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyClock, LegacyClock>();
        services.AddSingleton<Func<ILegacyClock>>(sp => () => sp.GetRequiredService<ILegacyClock>());

        using var app = new SharpBootBuilder()
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .ImportServiceCollection(services)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

        var factory = app.Resolve<Func<ILegacyClock>>();

        Assert.IsType<LegacyClock>(factory());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 导入的注册对条件装配可见(string backend)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyClock, LegacyClock>();

        using var app = new SharpBootBuilder()
            .Scan(typeof(ServiceCollectionImportTests).Assembly, "SharpBoot.Tests.Host")
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .ImportServiceCollection(services)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

        // LegacyClockConsumer 带 [ConditionalOnBean(typeof(ILegacyClock))]，
        // 说明导入发生在「阶段一 A」，早于用户组件条件求值。
        Assert.NotNull(app.Resolve<LegacyClockConsumer>());
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void 导入的实例注册返回同一对象(string backend)
    {
        var instance = new LegacyClock();
        var services = new ServiceCollection();
        services.AddSingleton<ILegacyClock>(instance);

        using var app = new SharpBootBuilder()
            .UseConfiguration(InMemoryConfigurationView.Empty)
            .ImportServiceCollection(services)
            .UseBackend(activator => BackendFixture.Get(backend).CreateBackend(activator))
            .Build();

        Assert.Same(instance, app.Resolve<ILegacyClock>());
    }
}
