namespace NetLens.Services.Tests;

using System.Net;
using System.Text.Json;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Ai;
using NetLens.Modules.Dissection;
using NetLens.Modules.Storage;
using NetLens.Modules.Update;
using NetLens.Services.Ai;
using NetLens.Services.Ai.Tools;
using NetLens.Services.Follow;
using NetLens.Services.Query;
using Xunit;

/// <summary>AI 续做（M13）：断路器、助手引擎、内置只读工具与 ManageProvidersUseCase。</summary>
public sealed class AiAssistantTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void CircuitBreaker_ThresholdCooldownAndReset_Work()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var breaker = new AiCircuitBreaker(3, TimeSpan.FromSeconds(30), clock);

        Assert.Equal(3, breaker.FailureThreshold);
        Assert.Equal(TimeSpan.FromSeconds(30), breaker.OpenDuration);
        Assert.False(breaker.IsOpen("openai"));
        Assert.Null(breaker.RemainingOpen("openai"));

        breaker.RecordFailure("openai");
        breaker.RecordFailure("openai");
        Assert.Equal(2, breaker.FailureCount("OpenAI"));
        Assert.False(breaker.IsOpen("openai"));

        breaker.RecordSuccess("openai");
        Assert.Equal(0, breaker.FailureCount("openai"));

        breaker.RecordFailure("openai");
        breaker.RecordFailure("openai");
        breaker.RecordFailure("openai");
        Assert.True(breaker.IsOpen("openai"));
        Assert.Equal(TimeSpan.FromSeconds(30), breaker.RemainingOpen("openai"));
        Assert.Equal(0, breaker.FailureCount("openai"));

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(breaker.IsOpen("openai"));
        Assert.Null(breaker.RemainingOpen("openai"));

        breaker.RecordFailure("deepseek");
        breaker.RecordFailure("deepseek");
        breaker.RecordFailure("deepseek");
        Assert.True(breaker.IsOpen("deepseek"));
        breaker.Reset("deepseek");
        Assert.False(breaker.IsOpen("deepseek"));
    }

    [Fact]
    public async Task Router_OpensCircuit_AfterRepeatedFailures_ThenFallsBackOffline()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var breaker = new AiCircuitBreaker(failureThreshold: 2, openDuration: TimeSpan.FromSeconds(30), clock: clock);
        var provider = new ToggleEngine { Fail = true };
        var warnings = new List<string>();
        var router = new AiEngineRouter(provider, OfflineAiEngine.Instance, warnings.Add, breaker, "stub");

        var first = await router.AskAsync(new AiQuestion("q1"), Ct);
        Assert.False(first.FromAi);
        Assert.Equal("AI-2001", first.ErrorCode);
        Assert.Equal(1, breaker.FailureCount("stub"));
        Assert.False(breaker.IsOpen("stub"));

        var second = await router.AskAsync(new AiQuestion("q2"), Ct);
        Assert.False(second.FromAi);
        Assert.Equal(2, provider.Calls);
        Assert.True(breaker.IsOpen("stub"));

        var third = await router.AskAsync(new AiQuestion("q3"), Ct);
        Assert.False(third.FromAi);
        Assert.Equal("AI-2001", third.ErrorCode);
        Assert.Equal(2, provider.Calls);
        Assert.Contains("断路器已打开", warnings[^1], StringComparison.Ordinal);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(breaker.IsOpen("stub"));
        provider.Fail = false;
        var fourth = await router.AskAsync(new AiQuestion("q4"), Ct);
        Assert.True(fourth.FromAi);
        Assert.Equal(3, provider.Calls);
        Assert.Equal(0, breaker.FailureCount("stub"));
    }

    [Fact]
    public async Task SettingsService_Breaker_TripsAfterRepeatedFailures_AndCanBeReset()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "ai-providers.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var engine = new ToggleEngine { Fail = true };
        using var service = new AiProviderSettingsService(
            path,
            new InMemorySecretStore(),
            log,
            clock,
            engineFactory: (_, _) => engine);
        await service.SetActiveAsync("openai", Ct);

        for (var i = 0; i < 3; i++)
        {
            var failed = await service.AskAsync("你好", Ct);
            Assert.False(failed.FromAi);
            Assert.Equal("AI-2001", failed.ErrorCode);
        }

        Assert.True(service.IsCircuitOpen("openai"));
        Assert.Equal(3, engine.Calls);
        var blocked = await service.AskAsync(new AiQuestion("再来一次", ["flow:1"]), Ct);
        Assert.False(blocked.FromAi);
        Assert.Equal("AI-2001", blocked.ErrorCode);
        Assert.Equal(3, engine.Calls);
        Assert.True(log.HasEvent(LogEvents.AiProviderDegraded));

        service.ResetCircuit("openai");
        Assert.False(service.IsCircuitOpen("openai"));
        engine.Fail = false;
        var ok = await service.AskAsync("恢复了吗", Ct);
        Assert.True(ok.FromAi);
        Assert.Equal(4, engine.Calls);
    }

    [Fact]
    public async Task AssistantEngine_AskExplainSummarize_RedactsAndCarriesContext()
    {
        var engine = new CapturingEngine();
        var assistant = new AssistantEngine(engine);

        var asked = await assistant.AskAsync("用户 alice@example.com 从 192.168.1.20 访问失败", ["flow:7"], Ct);
        Assert.True(asked.FromAi);
        Assert.NotNull(engine.Last);
        Assert.Equal("用户 <email> 从 <ip> 访问失败", engine.Last!.Prompt);
        Assert.Equal(["flow:7"], engine.Last.ContextRefs!);

        var packet = new PacketRecord
        {
            Id = 5,
            SessionId = 1,
            Sequence = 2,
            FlowId = 9,
            TopProtocol = ProtocolId.Ipv4,
            AppProtocol = ProtocolId.Http1,
            Direction = PacketDirection.Outbound,
            CapturedLength = 120,
            OriginalLength = 150,
            Verdict = PacketVerdict.Pass,
            Experts =
            [
                new ExpertInfo("http.slow", "http", ExpertSeverity.Warn, "响应慢", "耗时 2s", SuggestedFilter: "http.time > 1"),
            ],
        };
        await assistant.ExplainPacketAsync(packet, Ct);
        Assert.NotNull(engine.Last);
        Assert.Contains("包 #5", engine.Last!.Prompt, StringComparison.Ordinal);
        Assert.Contains("响应慢", engine.Last.Prompt, StringComparison.Ordinal);
        Assert.Equal(["packet:5"], engine.Last.ContextRefs!);

        var longText = new string('a', 5000);
        await assistant.SummarizeAsync("会话 3", longText, Ct);
        Assert.NotNull(engine.Last);
        Assert.Contains("会话 3", engine.Last!.Prompt, StringComparison.Ordinal);
        Assert.Contains("已截断", engine.Last.Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssistantEngine_Diagnose_KeepsHeuristic_WhenOffline()
    {
        var clock = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);
        var flow = new FlowSnapshot(
            7,
            new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 50000, IPAddress.Parse("10.0.0.2"), 80),
            FlowState.Established,
            ProtocolId.Http1,
            clock,
            clock.AddSeconds(1),
            100,
            1000,
            2000,
            new FlowMetrics(Retransmissions: 10, Resets: 1, RttMs: 400));
        var assistant = new AssistantEngine(OfflineAiEngine.Instance);

        var diagnosis = await assistant.DiagnoseAsync(flow, null, null, Ct);

        Assert.False(diagnosis.FromAi);
        Assert.Equal("AI-2001", diagnosis.ErrorCode);
        Assert.True(diagnosis.Heuristic.HasFindings);
        Assert.Equal(ExpertSeverity.Warn, diagnosis.Heuristic.Severity);
        Assert.Contains(diagnosis.Heuristic.Findings, finding => finding.Id == "tcp.retransmit" && finding.SuggestedFilter == "tcp.analysis.flags");
        Assert.Contains("流 7", diagnosis.Heuristic.Summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("看看 5xx 响应", "http.response.code >= 500")]
    [InlineData("404 的请求", "http.response.code >= 400 && http.response.code < 500")]
    [InlineData("为什么这么多重传", "tcp.analysis.retransmission")]
    [InlineData("只看被 RST 的连接", "tcp.flags.reset == 1")]
    [InlineData("SYN 握手包", "tcp.flags.syn == 1")]
    [InlineData("dns 域名解析", "dns")]
    [InlineData("https 证书", "tls")]
    [InlineData("http 请求响应", "http")]
    [InlineData("连接超时很慢", "tcp.analysis.retransmission")]
    [InlineData("随便看看", "tcp")]
    public void SuggestFilter_MapsKeywordsDeterministically(string text, string expected) =>
        Assert.Equal(expected, AssistantEngine.SuggestFilter(text).Filter);

    [Fact]
    public async Task AssistantEngine_GenerateFilter_UsesModelWhenValid_ElseFallsBack()
    {
        var offline = new AssistantEngine(OfflineAiEngine.Instance);
        var fallback = await offline.GenerateFilterAsync("看看 5xx 响应", Ct);
        Assert.False(fallback.FromAi);
        Assert.Equal("http.response.code >= 500", fallback.Filter);
        Assert.Equal("AI-2001", fallback.ErrorCode);
        Assert.Contains("5xx", fallback.Rationale!, StringComparison.Ordinal);

        var empty = await Assert.ThrowsAsync<NetLensException>(() => offline.GenerateFilterAsync("   ", Ct));
        Assert.Equal("ai.invalid_prompt", empty.Code);

        var model = new AssistantEngine(new StubAnswerEngine(new AiAnswer("```\nhttp.response.code >= 500\n```", FromAi: true, Model: "stub-1")));
        var generated = await model.GenerateFilterAsync("看服务端错误", Ct);
        Assert.True(generated.FromAi);
        Assert.Equal("http.response.code >= 500", generated.Filter);
        Assert.Null(generated.ErrorCode);
    }

    [Fact]
    public async Task ReadOnlyTools_WorkAgainstSessionStore_AndValidateArguments()
    {
        using var store = new InMemorySessionStore();
        var sessionId = await store.CreateSessionAsync("tools", CaptureMode.FileImport, CaptureSourceKind.File, null, Ct);
        await store.AppendPacketsAsync(
            sessionId,
            [
                new PacketRecord
                {
                    Sequence = 1,
                    TopProtocol = ProtocolId.Ethernet,
                    AppProtocol = ProtocolId.Http1,
                    Direction = PacketDirection.Outbound,
                    CapturedLength = 60,
                    OriginalLength = 60,
                    Verdict = PacketVerdict.Pass,
                    Timestamp = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero),
                },
                new PacketRecord
                {
                    Sequence = 2,
                    TopProtocol = ProtocolId.Ethernet,
                    AppProtocol = ProtocolId.Dns,
                    Direction = PacketDirection.Inbound,
                    CapturedLength = 80,
                    OriginalLength = 80,
                    Verdict = PacketVerdict.Pass,
                    Timestamp = new DateTimeOffset(2026, 12, 26, 8, 0, 1, TimeSpan.Zero),
                },
            ],
            Ct);
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        var query = new TrafficQueryService(store, pipeline);
        var follow = new FollowStreamService(store, pipeline);
        var registry = new AiToolRegistry();
        Assert.Equal(8, AiToolCatalog.RegisterDefaults(registry, query, follow, store));
        Assert.Equal(0, AiToolCatalog.RegisterDefaults(registry, query, follow, store));
        Assert.Equal(8, registry.Count);
        Assert.Contains("get_session_overview", AiToolCatalog.DefaultToolNames);

        var overview = await registry.InvokeAsync("get_session_overview", Args(new { sessionId }), Ct);
        Assert.Equal("tools", overview.GetProperty("name").GetString());
        Assert.Equal(2, overview.GetProperty("packetCount").GetInt32());
        Assert.Equal(0, overview.GetProperty("flowCount").GetInt32());
        Assert.Equal(140, overview.GetProperty("byteCount").GetInt64());

        var search = await registry.InvokeAsync("search_packets", Args(new { sessionId, limit = 1 }), Ct);
        Assert.Equal(1, search.GetProperty("count").GetInt32());
        Assert.Equal("Http1", search.GetProperty("packets")[0].GetProperty("appProtocol").GetString());
        var filtered = await registry.InvokeAsync("search_packets", Args(new { sessionId, protocol = "dns" }), Ct);
        Assert.Equal(1, filtered.GetProperty("count").GetInt32());
        Assert.Equal("Dns", filtered.GetProperty("packets")[0].GetProperty("appProtocol").GetString());
        var badLimit = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("search_packets", Args(new { sessionId, limit = 51 }), Ct));
        Assert.Equal("ai.tool_invalid_arguments", badLimit.Code);
        var badProtocol = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("search_packets", Args(new { sessionId, protocol = "nope" }), Ct));
        Assert.Equal("ai.tool_invalid_arguments", badProtocol.Code);

        var detail = await registry.InvokeAsync("get_packet_detail", Args(new { packetId = 1 }), Ct);
        Assert.Equal(1, detail.GetProperty("id").GetInt64());
        Assert.Equal(60, detail.GetProperty("capturedLength").GetInt32());
        var missingPacket = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("get_packet_detail", Args(new { packetId = 999 }), Ct));
        Assert.Equal("packet.not_found", missingPacket.Code);

        var statistics = await registry.InvokeAsync("get_statistics", Args(new { sessionId }), Ct);
        Assert.Equal(2, statistics.GetProperty("packetCount").GetInt32());
        Assert.Equal(2, statistics.GetProperty("sampledPackets").GetInt32());
        Assert.Equal(2, statistics.GetProperty("protocols").GetArrayLength());

        var flows = await registry.InvokeAsync("get_flow", Args(new { sessionId }), Ct);
        Assert.Equal(0, flows.GetProperty("count").GetInt32());
        var missingFlow = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("get_flow", Args(new { sessionId, flowId = 99 }), Ct));
        Assert.Equal("flow.not_found", missingFlow.Code);

        var followMissing = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("follow_stream", Args(new { sessionId, flowId = 1 }), Ct));
        Assert.Equal("follow.flow.not_found", followMissing.Code);

        var missingArgs = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("get_exchange", Args(new { sessionId }), Ct));
        Assert.Equal("ai.tool_invalid_arguments", missingArgs.Code);

        var filter = await registry.InvokeAsync("generate_display_filter", Args(new { text = "为什么这么多重传" }), Ct);
        Assert.Equal("tcp.analysis.retransmission", filter.GetProperty("filter").GetString());
        var emptyText = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("generate_display_filter", Args(new { text = " " }), Ct));
        Assert.Equal("ai.invalid_prompt", emptyText.Code);

        var unknownTool = await Assert.ThrowsAsync<NetLensException>(async () =>
            await registry.InvokeAsync("nope", Args(new { }), Ct));
        Assert.Equal("ai.tool_not_found", unknownTool.Code);
    }

    [Fact]
    public async Task ManageProvidersUseCase_ValidatesSavesTestsAndResets()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "ai-providers.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var engine = new ToggleEngine();
        using var settings = new AiProviderSettingsService(
            path,
            new InMemorySecretStore(),
            log,
            clock,
            engineFactory: (_, _) => engine);
        var useCase = new ManageProvidersUseCase(settings, new UseCaseRunner(log, clock));

        var listed = await useCase.ListAsync(Ct);
        Assert.True(listed.IsSuccess);
        Assert.Equal(4, listed.Value!.Count);

        var badSave = await useCase.SaveAsync(new SaveAiProviderCommand(new AiProviderDto("openai", "ftp://x", "m")), Ct);
        Assert.False(badSave.IsSuccess);
        Assert.Equal("ai.invalid_base_url", badSave.Error!.Code);
        Assert.Equal(ErrorKind.Validation, badSave.Error.Kind);

        var saved = await useCase.SaveAsync(new SaveAiProviderCommand(new AiProviderDto("custom", "http://127.0.0.1:1234/v1/", "my-model")), Ct);
        Assert.True(saved.IsSuccess);
        Assert.Contains(saved.Value!, item => item.Id == "custom" && item.BaseUrl == "http://127.0.0.1:1234/v1" && item.Model == "my-model");

        var active = await useCase.SetActiveAsync(new SetActiveAiProviderCommand("custom"), Ct);
        Assert.True(active.IsSuccess);
        Assert.Contains(active.Value!, item => item.Id == "custom" && item.IsActive);
        var badActive = await useCase.SetActiveAsync(new SetActiveAiProviderCommand("nope"), Ct);
        Assert.False(badActive.IsSuccess);
        Assert.Equal("ai.unknown_provider", badActive.Error!.Code);

        var keySet = await useCase.SetApiKeyAsync(new SetAiProviderKeyCommand("custom", "sk-1234567890"), Ct);
        Assert.True(keySet.IsSuccess);
        Assert.True(keySet.Value);
        var keyCleared = await useCase.SetApiKeyAsync(new SetAiProviderKeyCommand("custom", " "), Ct);
        Assert.True(keyCleared.IsSuccess);
        Assert.False(keyCleared.Value);

        var tested = await useCase.TestAsync(new TestAiProviderCommand("custom", "ping"), Ct);
        Assert.True(tested.IsSuccess);
        Assert.True(tested.Value!.Ok);
        Assert.Equal("stub-1", tested.Value.Model);
        var unknownTest = await useCase.TestAsync(new TestAiProviderCommand("nope"), Ct);
        Assert.True(unknownTest.IsSuccess);
        Assert.False(unknownTest.Value!.Ok);
        Assert.Equal("ai.unknown_provider", unknownTest.Value.ErrorCode);

        engine.Fail = true;
        for (var i = 0; i < 3; i++)
        {
            var failed = await settings.AskAsync("hi", Ct);
            Assert.False(failed.FromAi);
        }

        Assert.True(settings.IsCircuitOpen("custom"));
        var reset = await useCase.ResetCircuitAsync(new ResetAiCircuitCommand("custom"), Ct);
        Assert.True(reset.IsSuccess);
        Assert.False(reset.Value);
        Assert.False(settings.IsCircuitOpen("custom"));
    }

    private static JsonElement Args(object payload) => JsonSerializer.SerializeToElement(payload);

    private sealed class ToggleEngine : IAiEngine
    {
        public bool Fail { get; set; }

        public int Calls { get; private set; }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            Calls++;
            if (Fail)
            {
                throw new HttpRequestException("provider down");
            }

            return Task.FromResult(new AiAnswer("模型回答", FromAi: true, Model: "stub-1"));
        }
    }

    private sealed class CapturingEngine : IAiEngine
    {
        public AiQuestion? Last { get; private set; }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            Last = question;
            return Task.FromResult(new AiAnswer("模型回答", FromAi: true, Model: "stub-1"));
        }
    }

    private sealed class StubAnswerEngine(AiAnswer answer) : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) => Task.FromResult(answer);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-ai-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // 忽略清理失败。
            }
        }
    }
}
