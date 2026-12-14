using BenchmarkDotNet.Running;

namespace SharpBoot.Benchmarks;

/// <summary>
/// 基准入口。
/// </summary>
/// <remarks>
/// <code>
/// dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks
/// dotnet run -c Release --project benchmarks/SharpBoot.Benchmarks -- --filter *ResolveBenchmarks*
/// </code>
/// </remarks>
public static class Program
{
    public static void Main(string[] args)
        => BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}
