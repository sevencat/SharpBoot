namespace SharpBoot.Abstractions;

/// <summary>
/// 诊断级别。
/// </summary>
public enum SharpBootDiagnosticLevel
{
    /// <summary>普通信息。</summary>
    Information = 0,

    /// <summary>可疑配置或功能降级，不影响启动。</summary>
    Warning = 1,

    /// <summary>致命问题，启动应中止。</summary>
    Error = 2,
}

/// <summary>
/// 一条启动期诊断，例如「AOP 在 AOT 下已禁用」「某类型没有可代理接口」。
/// </summary>
public sealed class SharpBootDiagnostic
{
    /// <summary>级别。</summary>
    public required SharpBootDiagnosticLevel Level { get; init; }

    /// <summary>稳定的事件码，便于用户按码搜索或过滤，例如 <c>SB1001</c>。</summary>
    public required string Code { get; init; }

    /// <summary>可读消息。</summary>
    public required string Message { get; init; }

    /// <summary>相关类型；与类型无关的诊断为 <see langword="null"/>。</summary>
    public Type? Source { get; init; }

    /// <summary>返回用于日志输出的文本表示。</summary>
    /// <returns>形如 <c>[Warning] SB1001: AOP 已禁用 (Ns.FooService)</c> 的文本。</returns>
    public override string ToString()
        => Source is null
            ? $"[{Level}] {Code}: {Message}"
            : $"[{Level}] {Code}: {Message} ({Source.FullName})";
}

/// <summary>
/// 诊断输出目标。引擎在启动期通过它报告降级与异常情况。
/// </summary>
public interface ISharpBootDiagnostics
{
    /// <summary>写入一条诊断。</summary>
    /// <param name="diagnostic">诊断内容。</param>
    void Write(SharpBootDiagnostic diagnostic);
}
