namespace SharpBoot.Abstractions;

/// <summary>
/// 标识一个可解析的服务：服务类型加可选名称（对应 Spring 的 bean 名）。
/// </summary>
/// <param name="ServiceType">服务类型，通常是接口或基类。</param>
/// <param name="Name">
/// 可选名称。<see langword="null"/> 表示「按类型解析」使用的默认注册；
/// 非空时表示按名称解析，语义对齐 Spring 的 <c>@Qualifier</c>。
/// </param>
/// <remarks>
/// <see cref="Type"/> 按引用比较，因此同一类型的不同泛型闭合视为不同服务。
/// <c>default(ServiceKey)</c> 的 <see cref="ServiceType"/> 为 <see langword="null"/>，
/// 调用方应使用 <see cref="Of{TService}()"/> 构造。
/// </remarks>
public readonly record struct ServiceKey(Type ServiceType, string? Name)
{
    /// <summary>
    /// <c>[Primary]</c> 候选的专用服务名。使用不可打印字符作前缀，避免与用户声明的名称冲突。
    /// </summary>
    public const string PrimaryName = "\u0001primary";

    /// <summary>创建只按类型识别的服务键。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <returns>名称为空的服务键。</returns>
    public static ServiceKey Of<TService>() => new(typeof(TService), null);

    /// <summary>创建按类型识别、并带名称的服务键。</summary>
    /// <typeparam name="TService">服务类型。</typeparam>
    /// <param name="name">服务名称，不能为空。</param>
    /// <returns>带名称的服务键。</returns>
    public static ServiceKey Of<TService>(string name) => new(typeof(TService), name);

    /// <summary>创建服务键。</summary>
    /// <param name="serviceType">服务类型。</param>
    /// <param name="name">可选名称。</param>
    /// <returns>服务键。</returns>
    public static ServiceKey Of(Type serviceType, string? name = null) => new(serviceType, name);

    /// <summary>返回用于日志与异常消息的文本表示。</summary>
    /// <returns>形如 <c>Ns.IFoo</c> 或 <c>Ns.IFoo#main</c> 的文本。</returns>
    public override string ToString()
    {
        var typeName = ServiceType?.FullName ?? ServiceType?.Name ?? "<null>";
        return Name is null ? typeName : $"{typeName}#{Name}";
    }
}
