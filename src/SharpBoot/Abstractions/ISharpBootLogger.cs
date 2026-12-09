namespace SharpBoot.Abstractions;

/// <summary>
/// 日志级别。语义与常见日志框架一致。
/// </summary>
public enum SharpBootLogLevel
{
    /// <summary>最细粒度：每个类型、每个注入点的决策过程。</summary>
    Trace = 0,

    /// <summary>调试细节：每个组件的注册结果、条件求值。</summary>
    Debug = 1,

    /// <summary>关键节点：扫描了多少程序集、注册了多少组件。</summary>
    Information = 2,

    /// <summary>可疑但不影响运行：跳过、覆盖、降级。</summary>
    Warning = 3,

    /// <summary>装配失败。</summary>
    Error = 4,
}

/// <summary>
/// 装配期日志接口。
/// </summary>
/// <remarks>
/// <para>
/// 只定义这一个方法，是为了让接入成本足够低：内部用 <c>Microsoft.Extensions.Logging.ILogger</c>
/// 的项目写一个三行的适配器即可，不想引入日志时用 <see cref="NullSharpBootLogger.Instance"/>。
/// </para>
/// <para>
/// <b>调用方必须先查 <see cref="IsEnabled"/></b> 再拼接消息。扫描期会遍历大量类型，
/// 无条件拼接字符串会让「关掉日志」变成纯粹的浪费。
/// </para>
/// </remarks>
public interface ISharpBootLogger
{
    /// <summary>判断指定级别是否启用。</summary>
    /// <param name="level">级别。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    bool IsEnabled(SharpBootLogLevel level);

    /// <summary>写入一条日志。</summary>
    /// <param name="level">级别。</param>
    /// <param name="message">消息。</param>
    /// <param name="exception">可选异常。</param>
    void Log(SharpBootLogLevel level, string message, Exception? exception = null);
}

/// <summary>
/// 不输出任何日志的默认实现。
/// </summary>
public sealed class NullSharpBootLogger : ISharpBootLogger
{
    /// <summary>单例。</summary>
    public static NullSharpBootLogger Instance { get; } = new();

    private NullSharpBootLogger()
    {
    }

    /// <inheritdoc />
    public bool IsEnabled(SharpBootLogLevel level) => false;

    /// <inheritdoc />
    public void Log(SharpBootLogLevel level, string message, Exception? exception = null)
    {
    }
}

/// <summary>
/// 输出到控制台或任意 <see cref="TextWriter"/> 的简单实现。
/// </summary>
/// <remarks>
/// 面向快速排障：不需要任何日志框架就能看到装配过程。
/// 格式为 <c>[级别] 消息</c>，异常另起一行输出堆栈。
/// </remarks>
public sealed class TextWriterSharpBootLogger : ISharpBootLogger
{
    private readonly TextWriter _writer;
    private readonly SharpBootLogLevel _minimum;

    /// <summary>创建实例。</summary>
    /// <param name="writer">输出目标。</param>
    /// <param name="minimum">最低输出级别，默认 <see cref="SharpBootLogLevel.Information"/>。</param>
    public TextWriterSharpBootLogger(TextWriter writer, SharpBootLogLevel minimum = SharpBootLogLevel.Information)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _minimum = minimum;
    }

    /// <summary>输出到控制台。</summary>
    /// <param name="minimum">最低输出级别。</param>
    /// <returns>实例。</returns>
    public static TextWriterSharpBootLogger ToConsole(SharpBootLogLevel minimum = SharpBootLogLevel.Information)
        => new(Console.Out, minimum);

    /// <inheritdoc />
    public bool IsEnabled(SharpBootLogLevel level) => level >= _minimum;

    /// <inheritdoc />
    public void Log(SharpBootLogLevel level, string message, Exception? exception = null)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        _writer.Write('[');
        _writer.Write(level);
        _writer.Write("] ");
        _writer.WriteLine(message);

        if (exception is not null)
        {
            _writer.WriteLine(exception);
        }
    }
}
