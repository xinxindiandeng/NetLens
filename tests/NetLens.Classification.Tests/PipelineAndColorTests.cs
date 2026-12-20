namespace NetLens.Classification.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Classification;
using NetLens.Modules.Filtering;
using Xunit;

public sealed class PipelineAndColorTests
{
    [Fact]
    public async Task Pipeline_AggregatesCategoriesRiskEvidenceAndConfidence()
    {
        var pipeline = new ClassificationPipeline(ClassificationModule.CreateDefaultClassifiers());
        var input = ClassificationFixture.Input(
            ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1),
            "GET /secret HTTP/1.1\r\nAuthorization: Basic dXNlcjpwYXNz\r\n\r\n");

        var result = await pipeline.ClassifyAsync(input, CancellationToken.None);

        Assert.Equal(ClassificationCategories.Web, result.PrimaryCategory);
        Assert.Contains(ClassificationCategories.Web, result.Categories);
        Assert.Equal(ProtocolId.Http1, result.Protocol);
        Assert.Equal(RiskLevel.High, result.Risk);
        Assert.Contains(RiskTags.CleartextCredentials, result.RiskTags);
        Assert.Equal(0.9, result.Confidence, 3);
        Assert.Equal(ClassificationSource.Heuristic, result.Source);
        Assert.Contains(result.Evidence, item => item.ClassifierId == "protocol");
        Assert.Contains(result.Evidence, item => item.ClassifierId == "security-risk");
    }

    [Fact]
    public async Task Pipeline_IsolatesClassifierException_AndLogsCls2001()
    {
        var log = new RingBufferLogSink(32, LogLevel.Info);
        var pipeline = new ClassificationPipeline(
            [new ThrowingClassifier(), new ProtocolClassifier()],
            log);
        var input = ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1));

        var result = await pipeline.ClassifyAsync(input, CancellationToken.None);

        Assert.Equal(ClassificationCategories.Web, result.PrimaryCategory);
        var entry = Assert.Single(log.Snapshot(), item => item.EventId == LogEvents.ClassifierException);
        Assert.Equal(LogLevel.Warn, entry.Level);
        Assert.Contains("boom-classifier", entry.Message);
    }

    [Fact]
    public async Task Pipeline_CachesResultByFeatureHash()
    {
        var classifier = new CountingClassifier();
        var cache = new ClassificationCache(capacity: 16);
        var pipeline = new ClassificationPipeline([classifier], cache: cache);
        var input = ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1), "payload");

        var first = await pipeline.ClassifyAsync(input, CancellationToken.None);
        var second = await pipeline.ClassifyAsync(input, CancellationToken.None);

        Assert.Equal(1, classifier.Invocations);
        Assert.Equal(1, cache.Count);
        Assert.Same(first, second);
    }

    [Fact]
    public void ColorRuleEngine_ResolvesByPriority_SkipsDisabledAndInvalid()
    {
        var compiler = new FilterCompiler(FilteringModule.CreateDefaultFieldRegistry());
        ICompiledFilter? Compile(string expression)
        {
            var result = compiler.Compile(expression);
            return result.IsSuccess ? result.Filter : null;
        }

        var rules = new List<ColorRule>
        {
            new(Guid.NewGuid(), "低优先 TCP", "tcp", "#111111", "#FFFFFF", 10),
            new(Guid.NewGuid(), "禁用规则", "http", "#222222", "#FFFFFF", 100, Enabled: false),
            new(Guid.NewGuid(), "非法表达式", "tcp.port ==", "#333333", "#FFFFFF", 60),
            new(Guid.NewGuid(), "HTTP", "http", "#E8F5E9", "#1B5E20", 50),
        };
        var engine = new ColorRuleEngine(rules, Compile);
        Assert.Equal(2, engine.RuleCount);

        var tcpNode = new ProtocolNode(ProtocolId.Tcp, "tcp", "TCP", 0, 20);
        var dissection = ClassificationFixture.Dissection(ProtocolId.Tcp, tcpNode);
        var httpPacket = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1);
        var context = new FilterEvalContext(httpPacket, dissection);

        var color = engine.Resolve(in context);
        Assert.NotNull(color);
        Assert.Equal("#E8F5E9", color!.Background);
        Assert.Equal(rules[3].Id.ToString(), color.RuleId);

        var plainPacket = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Unknown);
        var tcpOnly = new FilterEvalContext(plainPacket, dissection);
        var fallback = engine.Resolve(in tcpOnly);
        Assert.NotNull(fallback);
        Assert.Equal("#111111", fallback!.Background);

        var noMatch = engine.Resolve(new FilterEvalContext(ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Unknown)));
        Assert.Null(noMatch);
    }

    private sealed class ThrowingClassifier : IClassifier
    {
        public string Id => "boom-classifier";

        public int Order => 5;

        public ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct) =>
            throw new InvalidOperationException("分类器内部错误");
    }

    private sealed class CountingClassifier : IClassifier
    {
        public int Invocations { get; private set; }

        public string Id => "counting";

        public int Order => 1;

        public ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct)
        {
            Invocations++;
            return ValueTask.FromResult(new ClassificationContribution(Category: "custom", Confidence: 0.7, Evidence: "计数"));
        }
    }
}
