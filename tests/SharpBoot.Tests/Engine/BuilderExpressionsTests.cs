using SharpBoot.Attributes;
using SharpBoot.Configuration;
using SharpBoot.Engine;
using SharpBoot.Expressions;
using SharpBoot.Tests.Engine.ExprSamples;

namespace SharpBoot.Tests.Engine
{
    /// <summary>
    /// <c>UseExpressions</c> 必须把表达式引擎交给默认的占位符解析器，
    /// 否则 <c>[Value("#{...}")]</c> 会在运行时报「未配置 IExpressionEngine」。
    /// </summary>
    /// <remarks>
    /// 这条回归测试走完整的 <see cref="SharpBootBuilder"/> 路径（而不是直接 new
    /// <c>PlaceholderPropertyResolver</c>）：只测解析器本身会掩盖「引擎没有把引擎传下去」的问题。
    /// </remarks>
    public sealed class BuilderExpressionsTests
    {
        private const string SampleNamespace = "SharpBoot.Tests.Engine.ExprSamples";

        [Fact]
        public void UseExpressions后Value表达式可求值()
        {
            using var app = new SharpBootBuilder()
                .Scan(typeof(BuilderExpressionsTests).Assembly, SampleNamespace)
                .UseConfiguration(new InMemoryConfigurationView(new Dictionary<string, string?>
                {
                    ["app:port"] = "8080",
                    ["app:tier"] = "pro",
                }))
                .UseExpressions(new DefaultExpressionEngine())
                .Build();

            var settings = app.Resolve<ExprSettings>();

            Assert.Equal(5, settings.Sum);
            Assert.Equal(8081, settings.NextPort);
            Assert.Equal("pro", settings.Tier);
        }
    }
}

namespace SharpBoot.Tests.Engine.ExprSamples
{
    /// <summary>用表达式取值的配置组件。</summary>
    [Component]
    public sealed class ExprSettings
    {
        /// <summary>纯表达式。</summary>
        [Value("#{2 + 3}")]
        public int Sum { get; set; }

        /// <summary>表达式里嵌套占位符。</summary>
        [Value("#{${app.port} + 1}")]
        public int NextPort { get; set; }

        /// <summary>表达式里引用配置字符串。</summary>
        [Value("#{'${app.tier}'}")]
        public string? Tier { get; set; }
    }
}
