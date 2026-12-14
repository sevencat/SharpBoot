using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Containers;

namespace SharpBoot.Tests.Abstractions;

/// <summary>
/// 契约层测试：锁定决策文档中最容易在实现期被悄悄改掉的几条。
/// </summary>
public sealed class ContractTests
{
    [Fact]
    public void BeanRegistration_默认生命周期必须是Singleton()
    {
        var registration = new BeanRegistration { ImplementationType = typeof(ContractTests) };

        Assert.Equal(BeanLifetime.Singleton, registration.Lifetime);
        Assert.False(registration.IsLazy);
        Assert.False(registration.IsPrimary);
        Assert.Empty(registration.Services);
        Assert.Empty(registration.DependsOn);
        Assert.Null(registration.Factory);
    }

    [Fact]
    public void ServiceKey_名称参与相等性比较()
    {
        var byType = ServiceKey.Of<IContainer>();
        var sameByType = ServiceKey.Of<IContainer>();
        var named = ServiceKey.Of<IContainer>("main");

        Assert.Equal(byType, sameByType);
        Assert.NotEqual(byType, named);
        Assert.Equal(byType.GetHashCode(), sameByType.GetHashCode());
    }

    [Fact]
    public void ServiceKey_ToString包含名称()
    {
        Assert.Equal(typeof(IContainer).FullName, ServiceKey.Of<IContainer>().ToString());
        Assert.Equal($"{typeof(IContainer).FullName}#main", ServiceKey.Of<IContainer>("main").ToString());
    }

    [Fact]
    public void NullProxyFactory_原样返回目标且不支持代理()
    {
        var target = new object();
        var result = NullProxyFactory.Instance.Create(typeof(IDisposable), target, []);

        Assert.Same(target, result);
        Assert.False(NullProxyFactory.Instance.IsSupported);
    }

    [Fact]
    public void IocModule_可被继承并覆写Configure()
    {
        var module = new SampleModule();
        module.Configure(new NullRegistrationContext());

        Assert.True(module.WasConfigured);
        Assert.IsAssignableFrom<IIocModule>(module);
    }

    private sealed class SampleModule : IocModule
    {
        public bool WasConfigured { get; private set; }

        public override void Configure(IRegistrationContext context)
        {
            Assert.NotNull(context);
            WasConfigured = true;
        }
    }

    private sealed class NullRegistrationContext : IRegistrationContext
    {
        public void Add(BeanRegistration registration) => throw new NotSupportedException();

        public void AddInstance(object instance, params ServiceKey[] services) => throw new NotSupportedException();

        public bool IsRegistered(ServiceKey key) => false;

        public int CountRegistrations(Type serviceType) => 0;
    }
}
