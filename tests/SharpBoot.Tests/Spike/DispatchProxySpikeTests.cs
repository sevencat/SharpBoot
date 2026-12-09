using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit.Abstractions;

namespace SharpBoot.Tests.Spike;

// spike 用的探针类型。刻意放在测试程序集里，不进入门面包。

/// <summary>无参方法的接口。</summary>
public interface IPlain
{
    /// <summary>无参无返回值。</summary>
    void Run();

    /// <summary>无参有返回值。</summary>
    int Count();
}

/// <summary>带值类型参数的接口。</summary>
public interface IValueArgs
{
    /// <summary>值类型参数。</summary>
    int Add(int left, int right);
}

/// <summary>带引用类型参数的接口。</summary>
public interface IRefArgs
{
    /// <summary>引用类型参数。</summary>
    string Echo(string text);
}

/// <summary>泛型约束接口，验证已知的 runtime 限制。</summary>
/// <typeparam name="T">实体类型。</typeparam>
public interface IRepository<T>
    where T : class
{
    /// <summary>按标识查询。</summary>
    T? Find(string id);
}

/// <summary>无泛型约束的对照接口。</summary>
/// <typeparam name="T">任意类型。</typeparam>
public interface IUnconstrained<T>
{
    /// <summary>回显输入。</summary>
    T Echo(T value);
}

/// <summary>内部接口，验证可见性影响。</summary>
internal interface IInternalService
{
    /// <summary>回显。</summary>
    string Ping(string input);
}

/// <summary>ref/out 参数接口。</summary>
public interface IRefOut
{
    /// <summary>ref 与 out 参数。</summary>
    void Transform(ref int value, out string text);
}

/// <summary>两个接口的实现类型，验证「只代理其中一个」的行为。</summary>
public interface IFirst
{
    /// <summary>回显。</summary>
    string First();
}

/// <summary>第二个接口。</summary>
public interface ISecond
{
    /// <summary>回显。</summary>
    string Second();
}

/// <summary>同时实现两个接口。</summary>
public sealed class TwoInterfaces : IFirst, ISecond
{
    /// <inheritdoc />
    public string First() => "first";

    /// <inheritdoc />
    public string Second() => "second";
}

/// <summary>最简目标实现。</summary>
public sealed class PlainTarget : IPlain
{
    /// <summary>调用次数。</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public void Run() => Calls++;

    /// <inheritdoc />
    public int Count() => 42;
}

/// <summary>值类型参数目标。</summary>
public sealed class ValueArgsTarget : IValueArgs
{
    /// <inheritdoc />
    public int Add(int left, int right) => left + right;
}

/// <summary>引用类型参数目标。</summary>
public sealed class RefArgsTarget : IRefArgs
{
    /// <inheritdoc />
    public string Echo(string text) => text;
}

/// <summary>
/// 记录被调用方法名的拦截器。
/// </summary>
/// <remarks>
/// <b>不能是 sealed</b>：DispatchProxy.Create 需要继承它来生成代理类型，
/// 密封类会在 Create 时抛 <see cref="ArgumentException"/>（而不是 NotSupportedException），
/// 这条在实现 IProxyFactory 时容易被忽略。
/// </remarks>
public class RecordingProxy : DispatchProxy
{
    /// <summary>目标实例。</summary>
    public object? Target { get; set; }

    /// <summary>被拦截的方法名。</summary>
    public List<string> Intercepted { get; } = [];

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        Intercepted.Add(targetMethod.Name);
        return targetMethod.Invoke(Target, args);
    }
}

/// <summary>
/// DispatchProxy 能力与边界实测：接口限定、泛型约束、可见性、object 成员、ref/out、性能。
/// </summary>
public sealed class DispatchProxySpikeTests
{
    private readonly ITestOutputHelper _output;

    public DispatchProxySpikeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void 接口代理可拦截调用并转发()
    {
        var target = new PlainTarget();
        var proxy = DispatchProxy.Create<IPlain, RecordingProxy>();
        var recorder = (RecordingProxy)(object)proxy;
        recorder.Target = target;

        proxy.Run();
        var count = proxy.Count();

        Assert.Equal(42, count);
        Assert.Equal(1, target.Calls);
        Assert.Equal(["Run", "Count"], recorder.Intercepted);
    }

    [Fact]
    public void 非接口类型无法代理()
    {
        // 抛的是 ArgumentException（不是网上常说的 NotSupportedException）；
        // IProxyFactory 不该依赖具体异常类型，应按「传入的是否接口」自行判断。
        var error = Assert.ThrowsAny<ArgumentException>(
            () => DispatchProxy.Create<PlainTarget, RecordingProxy>());

        _output.WriteLine($"非接口类型： {error.GetType().Name} — {error.Message}");
    }

    [Fact]
    public void 泛型约束接口在闭合为具体引用类型时可以代理()
    {
        // 与网上流传的「泛型约束接口无法代理」不同：.NET 10 上闭合为具体类型可以工作。
        var proxy = DispatchProxy.Create<IRepository<string>, RecordingProxy>();
        ((RecordingProxy)(object)proxy).Target = new StringRepository();

        Assert.Equal("found", proxy.Find("id"));

        // 无约束的泛型接口同样可以代理。
        var unconstrained = DispatchProxy.Create<IUnconstrained<int>, RecordingProxy>();
        ((RecordingProxy)(object)unconstrained).Target = new UnconstrainedTarget<int>();
        Assert.Equal(7, unconstrained.Echo(7));
    }

    [Fact]
    public void 对开放泛型接口本身创建代理会失败()
    {
        // dotnet/runtime#94096 的真实形态：拿开放泛型定义（IRepository<>）当接口类型。
        // 这对应「按开放泛型注册、运行时才闭合」的场景，必须在 IProxyFactory 里显式拦住。
        var openInterface = typeof(IRepository<>);

        var error = Assert.ThrowsAny<Exception>(
            () => DispatchProxy.Create(openInterface, typeof(RecordingProxy)));

        _output.WriteLine($"开放泛型接口 {openInterface.Name}： {error.GetType().Name} — {error.Message}");
    }

    [Fact]
    public void 内部接口可以代理()
    {
        // 实测 .NET 10 上 internal 接口能生成代理，与部分资料的说法不同。
        // 但代理类型与接口同程序集时才可用，跨程序集的 internal 接口无法这样用。
        var proxy = DispatchProxy.Create<IInternalService, RecordingProxy>();
        ((RecordingProxy)(object)proxy).Target = new InternalService();

        Assert.Equal("ping:x", proxy.Ping("x"));
    }

    [Fact]
    public void 代理类不能是密封的()
    {
        // 这条是踩出来的：DispatchProxy.Create 会继承指定的代理类，
        // 密封类直接失败，且异常是 ArgumentException（不是 NotSupportedException）。
        var error = Assert.ThrowsAny<Exception>(
            () => DispatchProxy.Create<IPlain, SealedProxy>());

        _output.WriteLine($"密封代理类： {error.GetType().Name} — {error.Message}");
        Assert.Contains("sealed", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 代理类必须是公开且非密封的()
    {
        var recorderType = typeof(RecordingProxy);

        Assert.True(recorderType.IsPublic);
        Assert.False(recorderType.IsSealed);
        Assert.Equal(typeof(DispatchProxy), recorderType.BaseType);
    }

    [Fact]
    public void object成员不被拦截()
    {
        var proxy = DispatchProxy.Create<IPlain, RecordingProxy>();
        var recorder = (RecordingProxy)(object)proxy;
        recorder.Target = new PlainTarget();

        _ = proxy.ToString();
        _ = proxy.GetHashCode();
        _ = proxy.Equals(proxy);

        // object 成员走代理类型自身的继承实现，不进入 Invoke。
        Assert.Empty(recorder.Intercepted);
        _output.WriteLine($"ToString 返回： {proxy}");
    }

    [Fact]
    public void 只代理其中一个接口时另一个不可用()
    {
        var target = new TwoInterfaces();

        var first = DispatchProxy.Create<IFirst, RecordingProxy>();
        ((RecordingProxy)(object)first).Target = target;

        Assert.Equal("first", first.First());

        // 代理对象只实现 IFirst，不能当成 ISecond 使用。
        Assert.False(first is ISecond);
    }

    [Fact]
    public void ref与out参数被正常传递()
    {
        var proxy = DispatchProxy.Create<IRefOut, RecordingProxy>();
        ((RecordingProxy)(object)proxy).Target = new RefOutTarget();

        var value = 10;
        proxy.Transform(ref value, out var text);

        Assert.Equal(20, value);
        Assert.Equal("20", text);
    }

    [Fact]
    public void 拦截开销测量()
    {
        const int iterations = 200_000;

        var target = new PlainTarget();
        var proxy = DispatchProxy.Create<IPlain, RecordingProxy>();
        ((RecordingProxy)(object)proxy).Target = target;

        // 预热，避免把 JIT 计入第一个测量。
        for (var i = 0; i < 100; i++)
        {
            _ = proxy.Count();
            _ = target.Count();
        }

        var direct = Measure(iterations, () => target.Count());
        var intercepted = Measure(iterations, () => proxy.Count());

        _output.WriteLine($"直调        ： {direct.TotalNanoseconds / iterations:F1} ns/次");
        _output.WriteLine($"代理拦截    ： {intercepted.TotalNanoseconds / iterations:F1} ns/次");
        _output.WriteLine($"倍数        ： {intercepted.TotalNanoseconds / direct.TotalNanoseconds:F1}x");

        Assert.True(intercepted > direct, "代理理应比直调慢，这条断言用于确认测量方法有效");
    }

    [Fact]
    public void 运行时是否支持动态代码()
    {
        var supported = RuntimeFeature.IsDynamicCodeSupported;
        var compiled = RuntimeFeature.IsDynamicCodeCompiled;

        _output.WriteLine($"IsDynamicCodeSupported = {supported}");
        _output.WriteLine($"IsDynamicCodeCompiled = {compiled}");

        // 当前测试环境是普通 JIT 运行时，两者都应为 true；
        // NativeAOT 下会是 false，此时 DispatchProxy.Create 抛 PlatformNotSupportedException。
        Assert.True(supported);
    }

    private static TimeSpan Measure(int iterations, Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            action();
        }

        stopwatch.Stop();
        return stopwatch.Elapsed;
    }

    private sealed class UnconstrainedTarget<T> : IUnconstrained<T>
    {
        public T Echo(T value) => value;
    }

    private sealed class StringRepository : IRepository<string>
    {
        public string? Find(string id) => "found";
    }

    private sealed class InternalService : IInternalService
    {
        public string Ping(string input) => "ping:" + input;
    }

    /// <summary>密封的代理类，用于验证 Create 的约束。</summary>
    public sealed class SealedProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }

    private sealed class RefOutTarget : IRefOut
    {
        public void Transform(ref int value, out string text)
        {
            value *= 2;
            text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
