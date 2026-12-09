using Microsoft.Extensions.DependencyInjection;
using SharpBoot.Abstractions;
using SharpBoot.Engine;

namespace SharpBoot.Host;

/// <summary>
/// 把已有的 <see cref="IServiceCollection"/> 注册导入 SharpBoot。
/// </summary>
/// <remarks>
/// <para>
/// 用于「存量代码已经用 MS.DI 注册、新代码用 SharpBoot 注解」的混合场景。
/// Web / Generic Host 场景不需要它——直接用 <see cref="SharpBootContainerBuilder"/> 作为容器工厂，
/// 宿主会把自己的服务集合交给它（见 §19）。
/// </para>
/// <para>
/// 本方法适合控制台、测试或库项目：把旧的服务集合并入 <see cref="SharpBootBuilder"/>。
/// </para>
/// <para>
/// <b>能力差异</b>：导入的注册没有扫描元数据，因此只有构造器注入生效；
/// 属性/字段注入、<c>[PostConstruct]</c>、AOP 织入都**不适用**。
/// 需要这些能力请把类型改成 <c>[Component]</c> 扫描。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var services = new ServiceCollection();
/// services.AddSingleton&lt;ILegacyService, LegacyService&gt;();
/// services.AddScoped&lt;LegacyUnitOfWork&gt;();
///
/// var app = new SharpBootBuilder()
///     .ScanAssemblies(typeof(Program).Assembly)
///     .ImportServiceCollection(services)          // 旧注册并入
///     .UseBackend(a => new AutofacContainerBackend(a))
///     .Build();
/// </code>
/// </example>
public static class ServiceCollectionImportExtensions
{
    /// <summary>把服务集合中的全部注册并入 SharpBoot 构建器。</summary>
    /// <param name="builder">SharpBoot 构建器。</param>
    /// <param name="services">已有的服务集合。</param>
    /// <returns>同一个构建器，便于链式调用。</returns>
    /// <remarks>
    /// 导入的注册在「阶段一 A」登记，因此后续扫描组件的条件装配（<c>OnBean</c> 等）能看到它们。
    /// 生命周期按 <see cref="ServiceDescriptor.Lifetime"/> 映射：
    /// <c>Singleton</c> → <c>Singleton</c>，<c>Scoped</c> → <c>Scoped</c>，<c>Transient</c> → <c>Prototype</c>。
    /// </remarks>
    public static SharpBootBuilder ImportServiceCollection(
        this SharpBootBuilder builder,
        IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(services);

        var index = SharpBootServiceIndex.Create(services);
        var registrations = SharpBootServiceIndex.Map(services, index);

        // 纯 MS.DI 项目没有任何注解组件，放开「必须指定扫描范围」的检查；
        // 与 SharpBootContainerBuilder 的处理一致。
        return builder
            .AllowEmptyScan()
            .AddModule(new ImportedServicesModule(registrations));
    }

    /// <summary>承载导入结果的模块。</summary>
    private sealed class ImportedServicesModule : IocModule
    {
        private readonly IReadOnlyList<BeanRegistration> _registrations;

        internal ImportedServicesModule(IReadOnlyList<BeanRegistration> registrations)
            => _registrations = registrations;

        public override void Configure(IRegistrationContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            foreach (var registration in _registrations)
            {
                context.Add(registration);
            }
        }
    }
}
