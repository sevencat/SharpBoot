using SharpBoot.Abstractions;
using SharpBoot.Attributes;

namespace SharpBoot.Samples.WebHost;

/// <summary>从配置读取问候语的扫描组件。</summary>
[Component]
public sealed class GreetingService
{
    /// <summary>创建实例。</summary>
    /// <param name="text">问候语，来自配置键 <c>app.greeting</c>。</param>
    public GreetingService([Value("${app.greeting:hello}")] string text)
        => Text = text;

    /// <summary>问候文本。</summary>
    public string Text { get; }
}

/// <summary>每请求一个实例：同一个 HTTP 请求内共享，跨请求不同。</summary>
[Component]
[Scope(BeanLifetime.Scoped)]
public sealed class RequestStamp
{
    /// <summary>本次请求作用域的标识。</summary>
    public Guid Id { get; } = Guid.NewGuid();
}
