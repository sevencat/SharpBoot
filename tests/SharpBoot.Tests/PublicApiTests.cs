using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Containers;
using SharpBoot.Host;

namespace SharpBoot.Tests.Abstractions;

/// <summary>
/// 公开 API 与打包边界守卫。
/// </summary>
/// <remarks>
/// 这几条是架构约束，不是行为测试：它们一旦退让，交付形态（零依赖门面 + 单后端 +
/// 宿主承担 Microsoft 依赖）就会悄悄失效，而普通测试抓不到。
/// </remarks>
public sealed class PublicApiTests
{
    [Fact]
    public void 只有门面与宿主两个程序集()
    {
        Assert.Equal("SharpBoot", typeof(IContainer).Assembly.GetName().Name);
        Assert.Equal("SharpBoot.Host", typeof(SharpBootContainerBuilder).Assembly.GetName().Name);
    }

    [Fact]
    public void 门面不引用任何NuGet包()
    {
        var references = typeof(IContainer).Assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        // 门面只应依赖 BCL。配置抽象与 .env 解析都是自己实现的，
        // Microsoft.Extensions.* 的适配在 SharpBoot.Host（见 docs/decisions.md §6.1）。
        Assert.DoesNotContain(
            references,
            static name => name.StartsWith("Microsoft.", StringComparison.Ordinal));
    }

    [Fact]
    public void 公开API不暴露任何容器厂商类型()
    {
        var offenders = new List<string>();

        foreach (var type in new[] { typeof(IContainer).Assembly, typeof(SharpBootContainerBackend).Assembly }
            .SelectMany(static assembly => assembly.GetExportedTypes()))
        {
            foreach (var referenced in ReferencedTypesOf(type))
            {
                var ns = referenced.Namespace;
                if (ns is null)
                {
                    continue;
                }

                if (ns.StartsWith("Autofac", StringComparison.Ordinal)
                    || ns.StartsWith("DryIoc", StringComparison.Ordinal)
                    || ns.StartsWith("Castle", StringComparison.Ordinal))
                {
                    offenders.Add($"{type.FullName} -> {referenced.FullName}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void 门面公开API不暴露MicrosoftExtensionsConfiguration()
    {
        var offenders = new List<string>();

        foreach (var type in typeof(IContainer).Assembly.GetExportedTypes())
        {
            foreach (var referenced in ReferencedTypesOf(type))
            {
                var ns = referenced.Namespace;
                if (ns is not null
                    && ns.StartsWith("Microsoft.Extensions.Configuration", StringComparison.Ordinal))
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
        var names = typeof(IContainer).Assembly.GetExportedTypes().Select(t => t.Name).ToArray();

        Assert.Contains("IocModule", names);
        Assert.Contains("IIocModule", names);
        Assert.DoesNotContain("Module", names);
        Assert.DoesNotContain("ApplicationModule", names);
    }

    [Fact]
    public void 宿主包只暴露自己的类型()
    {
        var assembly = typeof(SharpBootContainerBuilder).Assembly;
        Assert.Equal("SharpBoot.Host", assembly.GetName().Name);

        Assert.All(
            assembly.GetExportedTypes(),
            static type => Assert.StartsWith("SharpBoot", type.Namespace ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void 宿主包不引用任何容器厂商()
    {
        var references = typeof(SharpBootContainerBuilder).Assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, static name => name.StartsWith("Autofac", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("DryIoc", StringComparison.Ordinal));
        Assert.DoesNotContain(references, static name => name.StartsWith("Castle", StringComparison.Ordinal));
    }

    [Fact]
    public void 宿主包只依赖配置与DI的抽象包()
    {
        // 宿主包只做 IConfiguration → SharpBoot 的桥接与 IServiceProviderFactory 桥接：
        // 具体的配置源（JSON / 环境变量 / 命令行 / 文件提供者）由用户的应用程序自己引用并构建，
        // 这样宿主包的依赖最小。断言它不把具体配置包带进来（见 docs/decisions.md §6.1）。
        var references = typeof(SharpBootContainerBuilder).Assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();

        Assert.Contains("Microsoft.Extensions.Configuration.Abstractions", references);
        Assert.Contains("Microsoft.Extensions.DependencyInjection.Abstractions", references);
        Assert.DoesNotContain("Microsoft.Extensions.Configuration", references);
        Assert.DoesNotContain("Microsoft.Extensions.Configuration.Json", references);
        Assert.DoesNotContain("Microsoft.Extensions.Configuration.EnvironmentVariables", references);
        Assert.DoesNotContain("Microsoft.Extensions.Configuration.CommandLine", references);
        Assert.DoesNotContain("Microsoft.Extensions.FileProviders.Abstractions", references);
    }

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
