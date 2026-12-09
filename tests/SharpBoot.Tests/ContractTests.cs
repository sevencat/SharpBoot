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
    public void DryIoc后端不暴露任何DryIoc类型()
    {
        // 四个交付包互斥，本测试项目只引用 Autofac 后端；DryIoc 的同类检查
        // 在 SharpBoot.Tests.DryIoc 里执行（它引用 DryIoc 后端包）。
        var assembly = DryIocAssembly;
        if (assembly is null)
        {
            return;
        }

        Assert.Equal("SharpBoot.DryIoc", assembly.GetName().Name);

        // DryIoc 以源码内嵌且 public 类型已改为 internal：
        // 若这里能拿到 public 的 DryIoc 类型，说明内嵌方式退化成了普通引用。
        var leaked = assembly
            .GetExportedTypes()
            .Where(static type => type.Namespace is not null
                && type.Namespace.StartsWith("DryIoc", StringComparison.Ordinal))
            .Select(static type => type.FullName)
            .ToList();

        Assert.Empty(leaked);

        // 公开面应当只有我们自己的类型（命名空间以 SharpBoot 开头）。
        Assert.All(
            assembly.GetExportedTypes(),
            static type => Assert.StartsWith("SharpBoot", type.Namespace ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void DryIoc后端确实内嵌了容器实现()
    {
        var assembly = DryIocAssembly;
        if (assembly is null)
        {
            return;
        }

        var embedded = assembly
            .GetTypes()
            .Where(static type => type.Namespace is not null
                && type.Namespace.StartsWith("DryIoc", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(embedded);
        Assert.All(embedded, static type => Assert.False(type.IsPublic));
    }

    /// <summary>按反射探测 DryIoc 后端程序集；当前项目未引用时返回 <see langword="null"/>。</summary>
    private static Assembly? DryIocAssembly
        => Type.GetType("SharpBoot.DryIoc.DryIocContainerBackend, SharpBoot.DryIoc", throwOnError: false)?.Assembly;

    [Fact]
    public void 公开API不暴露容器类型()
    {
        var offenders = new List<string>();

        foreach (var type in ExportedTypes())
        {
            // 配置适配层的公开签名必须暴露 IConfiguration（AsSharpBootView 就是为此存在），
            // 这是刻意保留的桥接类型，因此对该命名空间放行 Microsoft.Extensions.Configuration。
            var isConfigBridge = type.Namespace is not null
                && type.Namespace.StartsWith("SharpBoot.Configuration.Microsoft", StringComparison.Ordinal);

            foreach (var referenced in ReferencedTypesOf(type))
            {
                var ns = referenced.Namespace;
                if (ns is null)
                {
                    continue;
                }

                var containerLeak = ns.StartsWith("Autofac", StringComparison.Ordinal)
                    || ns.StartsWith("DryIoc", StringComparison.Ordinal)
                    || ns.StartsWith("Castle", StringComparison.Ordinal);

                var configLeak = !isConfigBridge
                    && ns.StartsWith("Microsoft.Extensions.Configuration", StringComparison.Ordinal);

                if (containerLeak || configLeak)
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

    [Fact]
    public void 后端程序集不引用任何具体容器程序集()
    {
        var references = typeof(AutofacContainerBackend).Assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        // 合并后容器已内嵌，不应再有 Autofac 的程序集引用。
        // 对 SharpBoot 的引用是正常的（门面包），SharpBoot.dll 被误合并的情况
        // 由「后端程序集不包含 SharpBoot 命名空间的类型」单独守。
        Assert.DoesNotContain(references, name => name.StartsWith("Autofac", StringComparison.Ordinal));
        Assert.DoesNotContain("DryIoc", references);
        Assert.DoesNotContain("Castle", references);
    }

    [Fact]
    public void 后端程序集只包含自己的类型()
    {
        var backendAssembly = typeof(AutofacContainerBackend).Assembly;

        // 这条守的是合并事故：ILRepack 若把 SharpBoot.dll 也内联进来，
        // SharpBoot.Abstractions 会出现第二份 internal 副本，
        // 下游调用后端时以 MissingMethodException 炸掉，且原因极难定位。
        //
        // 配置适配层已收进门面，后端包里**只允许**出现自己的命名空间。
        // 其余 SharpBoot.* （Abstractions/Attributes/Engine/Expressions/Configuration...）一律不允许。
        var leaked = backendAssembly
            .GetTypes()
            .Where(static type => type.Namespace is not null
                && type.Namespace.StartsWith("SharpBoot", StringComparison.Ordinal))
            .Where(static type => type.Namespace != "SharpBoot.Autofac"
                && !type.Namespace!.StartsWith("SharpBoot.Autofac.", StringComparison.Ordinal))
            .Select(static type => type.FullName)
            .ToList();

        Assert.Empty(leaked);
    }

    [Fact]
    public void 后端程序集确实内嵌了容器实现()
    {
        var backendAssembly = typeof(AutofacContainerBackend).Assembly;

        // 内嵌后的容器类型应当是 internal：既证明合并成功，也证明不可能被外部误用。
        var embedded = backendAssembly
            .GetTypes()
            .Where(static type => type.Namespace is not null
                && type.Namespace.StartsWith("Autofac", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(embedded);
        Assert.All(embedded, static type => Assert.False(type.IsPublic));
    }

    [Fact]
    public void 门面包不引用任何容器程序集()
    {
        var references = typeof(IContainer).Assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, static name => name.StartsWith("Autofac", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("DryIoc", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("Castle", StringComparison.Ordinal));

        // 配置适配层已收进门面（见 docs/decisions.md §6.1），因此引用
        // Microsoft.Extensions.Configuration.* 是预期行为，不再断言其不存在。
        // 「不泄漏容器类型」由 公开API不暴露容器类型 单独守。
    }

    [Fact]
    public void 宿主包只暴露自己的类型且不引用容器厂商()
    {
        var assembly = typeof(SharpBoot.Host.SharpBootServiceProvider).Assembly;
        Assert.Equal("SharpBoot.Host", assembly.GetName().Name);

        // 公开面只有自己的类型：实现的 IServiceProvider 等接口来自 DI.Abstractions，
        // 不会作为本程序集的导出类型出现。
        Assert.All(
            assembly.GetExportedTypes(),
            static type => Assert.StartsWith("SharpBoot.Host", type.Namespace ?? string.Empty, StringComparison.Ordinal));

        var references = assembly.GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, static name => name.StartsWith("Autofac", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("DryIoc", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("Castle", StringComparison.Ordinal));
        Assert.DoesNotContain(
            references,
            static name => name.StartsWith("Microsoft.Extensions.Configuration", StringComparison.Ordinal));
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
