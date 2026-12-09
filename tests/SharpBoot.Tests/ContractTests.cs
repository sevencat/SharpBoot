using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Autofac;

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

/// <summary>
/// 公开 API 守卫：门面与实现包的公开签名里不允许出现任何具体容器类型。
/// </summary>
public sealed class PublicApiTests
{
    [Fact]
    public void 程序集名称不带厂商前缀()
    {
        Assert.Equal("SharpBoot", typeof(IContainer).Assembly.GetName().Name);
        Assert.Equal("SharpBoot.Autofac", typeof(AutofacContainerBackend).Assembly.GetName().Name);
    }

    [Fact]
    public void 公开API不暴露容器类型()
    {
        var offenders = new List<string>();

        foreach (var type in ExportedTypes())
        {
            foreach (var referenced in ReferencedTypesOf(type))
            {
                var ns = referenced.Namespace;
                if (ns is not null
                    && (ns.StartsWith("Autofac", StringComparison.Ordinal)
                        || ns.StartsWith("DryIoc", StringComparison.Ordinal)
                        || ns.StartsWith("Castle", StringComparison.Ordinal)))
                {
                    offenders.Add($"{type.FullName} -> {referenced.FullName}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void 公开API不再使用Module这类易冲突命名()
    {
        var names = ExportedTypes().Select(t => t.Name).ToArray();

        Assert.Contains("IocModule", names);
        Assert.Contains("IIocModule", names);
        Assert.DoesNotContain("Module", names);
        Assert.DoesNotContain("ApplicationModule", names);
    }

    private static IEnumerable<Type> ExportedTypes()
        => new[] { typeof(IContainer).Assembly, typeof(AutofacContainerBackend).Assembly }
            .SelectMany(assembly => assembly.GetExportedTypes());

    private static IEnumerable<Type> ReferencedTypesOf(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.DeclaredOnly;

        if (type.BaseType is not null)
        {
            yield return type.BaseType;
        }

        foreach (var iface in type.GetInterfaces())
        {
            yield return iface;
        }

        foreach (var property in type.GetProperties(flags))
        {
            yield return property.PropertyType;
        }

        foreach (var field in type.GetFields(flags))
        {
            yield return field.FieldType;
        }

        foreach (var method in type.GetMethods(flags))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }

        foreach (var ctor in type.GetConstructors(flags))
        {
            foreach (var parameter in ctor.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }
    }
}
