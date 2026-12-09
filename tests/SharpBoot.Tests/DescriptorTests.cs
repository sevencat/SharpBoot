using System.Reflection;
using SharpBoot.Abstractions;
using SharpBoot.Attributes;
using SharpBoot.Metadata;

namespace SharpBoot.Tests.Metadata;

/// <summary>
/// 元数据模型的默认值与非空约定。
/// </summary>
public sealed class DescriptorTests
{
    [Fact]
    public void ComponentDescriptor默认生命周期为Singleton且集合非空()
    {
        var descriptor = new ComponentDescriptor { ImplementationType = typeof(DescriptorTests) };

        Assert.Equal(BeanLifetime.Singleton, descriptor.Lifetime);
        Assert.Equal(RegistrationSource.Component, descriptor.Source);
        Assert.False(descriptor.IsPrimary);
        Assert.False(descriptor.IsLazy);
        Assert.Empty(descriptor.Services);
        Assert.Empty(descriptor.InjectionPoints);
        Assert.Empty(descriptor.Conditions);
        Assert.Empty(descriptor.DependsOn);
    }

    [Fact]
    public void ComponentDescriptor优先使用组件名作为显示名()
    {
        var unnamed = new ComponentDescriptor { ImplementationType = typeof(DescriptorTests) };
        Assert.Equal(nameof(DescriptorTests), unnamed.DisplayName);

        var named = new ComponentDescriptor
        {
            ImplementationType = typeof(DescriptorTests),
            Component = new ComponentAttribute("custom"),
        };
        Assert.Equal("custom", named.DisplayName);
    }

    [Fact]
    public void ComponentDescriptor的ToString包含生命周期与服务列表()
    {
        var descriptor = new ComponentDescriptor
        {
            ImplementationType = typeof(DescriptorTests),
            Services = [ServiceKey.Of<IContainer>()],
        };

        var text = descriptor.ToString();

        Assert.Contains("Singleton", text, StringComparison.Ordinal);
        Assert.Contains(typeof(IContainer).Name, text, StringComparison.Ordinal);
    }

    [Fact]
    public void InjectionPoint能区分配置注入与依赖注入()
    {
        var property = typeof(DescriptorTests).GetProperty(
            nameof(Probe),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        var byValue = new InjectionPoint
        {
            Kind = InjectionKind.Property,
            Member = property,
            TargetType = property.PropertyType,
            DisplayName = "Probe",
            ValueText = "${probe:1}",
        };
        var byType = new InjectionPoint
        {
            Kind = InjectionKind.Property,
            Member = property,
            TargetType = property.PropertyType,
            DisplayName = "Probe",
        };

        Assert.True(byValue.IsConfigurationValue);
        Assert.False(byType.IsConfigurationValue);
        Assert.Equal(EnvironmentVariableMode.Fallback, byValue.EnvironmentVariableMode);
        Assert.True(byValue.Required);
    }

    [Fact]
    public void AspectDescriptor与PointcutDescriptor可表达完整切面()
    {
        var pointcut = new PointcutAttribute("execution(* *Service.*(..))");
        var descriptor = new AspectDescriptor
        {
            AspectType = typeof(DescriptorTests),
            Order = 5,
            Pointcuts =
            [
                new PointcutDescriptor
                {
                    Pointcut = pointcut,
                    Before = typeof(DescriptorTests).GetMethod(nameof(BeforeProbe))!,
                },
            ],
        };

        Assert.Equal(5, descriptor.Order);
        Assert.Single(descriptor.Pointcuts);
        Assert.Equal("execution(* *Service.*(..))", descriptor.Pointcuts[0].ToString());
        Assert.Contains("1 pointcuts", descriptor.ToString(), StringComparison.Ordinal);
    }

    private int Probe { get; set; }

    private static void BeforeProbe()
    {
    }
}
