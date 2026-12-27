namespace NetLens.Services.Tests;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Modules.Update;
using NetLens.Services.Ai;
using NetLens.Services.Analysis;
using NetLens.Services.Filtering;
using NetLens.Services.Query;
using Xunit;

/// <summary>洞察引擎：离线启发式归因、合并排序、LLM 严格 JSON 综合与证据校验、流式分块、字段解释、改包影响与门面接线。</summary>
public sealed class InsightEngineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset BaseTime = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AnalyzeAsync_ExpertHits_MergeIntoRankedInsights()
    {
        var (store, engine, sessionId) = await BuildAsync(
            Packet(1, expert: Retransmit()),
            Packet(2, expert: Retransmit()));
        using var _ = store;

        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId));
        var report = await engine.AnalyzeAsync(request, null, Ct);

        Assert.Equal(AnalysisRunKind.Heuristic, report.Engine);
        Assert.Equal(sessionId, report.SessionId);
        Assert.Equal(2, report.Stats.InputPackets);
        Assert.Equal(1, report.Stats.InputFlows);
        Assert.False(report.Stats.UsedLlm);
        Assert.Empty(report.Warnings);

        Assert.Equal(2, report.Insights.Count);
        var finding = report.Insights[0];
        Assert.Equal(AnalysisKind.Performance, finding.Kind);
        Assert.Equal(InsightSeverity.Medium, finding.Severity);
        Assert.Equal("重传 3 次", finding.Title);
        Assert.Contains("共 2 个包命中", finding.Summary, StringComparison.Ordinal);
        Assert.Equal(2, finding.Evidence.Count);
        Assert.All(finding.Evidence, evidence => Assert.StartsWith("E", evidence.Id, StringComparison.Ordinal));
        Assert.Equal(0.8, finding.Confidence, 3);

        var overview = report.Insights[1];
        Assert.Equal(AnalysisKind.General, overview.Kind);
        Assert.Contains("范围概览：2 包", overview.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalyzeAsync_RespectsMaxInsights_AndWarnsTruncation()
    {
        var (store, engine, sessionId) = await BuildAsync(Packet(1, expert: Retransmit()), Packet(2, expert: ServerError()));
        using var _ = store;

        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId), MaxInsights: 1);
        var report = await engine.AnalyzeAsync(request, null, Ct);

        var insight = Assert.Single(report.Insights);
        Assert.Equal(InsightSeverity.High, insight.Severity);
        Assert.Equal(3, report.Stats.AnalyzerInsights);
        Assert.Contains(report.Warnings, warning => warning.Contains("analysis.truncated", StringComparison.Ordinal));
    }

    [Fact]
    public void AnalysisPlaybookCatalog_ResolvesExplicitKindThenFallback()
    {
        static AnalysisRequest Request(AnalysisKind kind, string? playbookId = null) =>
            new(kind, new AnalysisScope(AnalysisScopeKind.Session, SessionId: 1), PlaybookId: playbookId);

        Assert.Equal("security", AnalysisPlaybookCatalog.Resolve(Request(AnalysisKind.General, " SECURITY ")).Id);
        Assert.Equal("root-cause", AnalysisPlaybookCatalog.Resolve(Request(AnalysisKind.RootCause)).Id);
        Assert.Equal("security", AnalysisPlaybookCatalog.Resolve(Request(AnalysisKind.Security)).Id);
        Assert.Equal("general", AnalysisPlaybookCatalog.Resolve(Request(AnalysisKind.General)).Id);
        Assert.Equal("general", AnalysisPlaybookCatalog.Resolve(Request(AnalysisKind.General, "no-such-playbook")).Id);
        Assert.False(AnalysisPlaybookCatalog.TryGet("no-such-playbook", out _));
    }

    [Fact]
    public async Task AnalyzeAsync_WithPlaybook_FiltersKindsSkipsOverviewAndBackfillsId()
    {
        var (store, engine, sessionId) = await BuildAsync(Packet(1, expert: Retransmit()), Packet(2, expert: ServerError()));
        using var dispose = store;

        var scope = new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId);

        var rootCause = await engine.AnalyzeAsync(new AnalysisRequest(AnalysisKind.General, scope, PlaybookId: "root-cause"), null, Ct);
        Assert.Equal(3, rootCause.Insights.Count);
        Assert.All(rootCause.Insights, insight => Assert.Equal("root-cause", insight.PlaybookId));
        Assert.Contains(rootCause.Insights, insight => insight.Kind == AnalysisKind.ProtocolError);

        var security = await engine.AnalyzeAsync(new AnalysisRequest(AnalysisKind.General, scope, PlaybookId: "security"), null, Ct);
        Assert.Empty(security.Insights);
        Assert.Equal(0, security.Stats.AnalyzerInsights);
    }

    [Fact]
    public async Task AnalyzeAsync_UnsupportedScope_ReturnsWarningInsteadOfThrowing()
    {
        var (store, engine, _) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;

        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Exchange, ExchangeIds: [7]));
        var report = await engine.AnalyzeAsync(request, null, Ct);

        Assert.Empty(report.Insights);
        Assert.Contains(report.Warnings, warning => warning.Contains("analysis.scope_unsupported", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnalyzeStreamingAsync_EmitsProgressInsightsAndDone()
    {
        var (store, engine, sessionId) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;

        var events = new List<AnalysisStreamEvent>();
        await foreach (var evt in engine.AnalyzeStreamingAsync(
            new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            Ct))
        {
            events.Add(evt);
        }

        Assert.Equal(AnalysisStreamEventKind.Progress, events[0].Kind);
        Assert.Equal(AnalysisStreamEventKind.Done, events[^1].Kind);
        Assert.Equal(2, events[^1].Progress!.InsightsSoFar);
        Assert.Equal(2, events.Count(evt => evt.Kind == AnalysisStreamEventKind.AnalyzerInsight));
    }

    [Fact]
    public async Task ExplainFieldAsync_UsesPacketFactsAndExperts_AndThrowsWhenMissing()
    {
        var (store, engine, _) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;

        var insight = await engine.ExplainFieldAsync(1, "tcp.analysis.flags", new AiRunOptions(), Ct);
        Assert.Equal(AnalysisKind.FieldExplain, insight.Kind);
        Assert.Equal(InsightSeverity.Medium, insight.Severity);
        Assert.Contains("tcp.analysis.flags", insight.Title, StringComparison.Ordinal);
        Assert.Equal(2, insight.Evidence.Count);

        var missing = await Assert.ThrowsAsync<NetLensException>(() => engine.ExplainFieldAsync(999, "tcp.seq", new AiRunOptions(), Ct));
        Assert.Equal("analysis.packet_not_found", missing.Error.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);
    }

    [Fact]
    public async Task VerifyModificationAsync_MapsVerdictFromLineageLinks()
    {
        var (store, engine, _) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;

        var lineageId = Guid.NewGuid();
        var lineage = Lineage(lineageId, [Link(lineageId, 0.9)]);
        var verified = await engine.VerifyModificationAsync(lineageId, lineage, EmptyServices.Instance, Ct);
        Assert.Equal(RecaptureVerdict.AppliedAsIntended, verified.Verdict);
        Assert.Equal(0.9, verified.ByteSimilarity, 3);
        var insight = Assert.Single(verified.Insights!);
        Assert.Equal(AnalysisKind.ModificationImpact, insight.Kind);
        Assert.Equal(InsightSeverity.Info, insight.Severity);
        Assert.NotEmpty(verified.EvidenceIds);

        var noLink = await engine.VerifyModificationAsync(lineageId, Lineage(lineageId, []), EmptyServices.Instance, Ct);
        Assert.Equal(RecaptureVerdict.NoResponse, noLink.Verdict);
        Assert.Equal(InsightSeverity.Medium, Assert.Single(noLink.Insights!).Severity);
    }

    [Fact]
    public async Task PacketAnalysisService_WithEngine_AnalyzesAndCaches()
    {
        var (store, engine, sessionId) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        using var service = new PacketAnalysisService(engine, clock: new FakeClock(BaseTime));
        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId));

        var first = await service.AnalyzeAsync(request, null, Ct);
        Assert.NotEmpty(first.Insights);
        Assert.Equal(AnalysisRunKind.Heuristic, first.Engine);

        var second = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal(1, second.Stats.CacheHits);
    }

    [Fact]
    public async Task AnalyzeAsync_WithLlm_SynthesizesVerifiedInsights()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: ServerError()), Packet(2, expert: ServerError()));
        using var dispose = store;
        using var settings = await SettingsAsync(new FakeStreamingEngine(LlmJson("E1")));
        var engine = new InsightEngine(
            new TrafficQueryService(store),
            clock: new FakeClock(BaseTime),
            synthesizer: new LlmInsightSynthesizer(settings, new FakeClock(BaseTime)));

        var report = await engine.AnalyzeAsync(
            new AnalysisRequest(AnalysisKind.RootCause, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            null,
            Ct);

        Assert.Equal(AnalysisRunKind.Hybrid, report.Engine);
        Assert.True(report.Stats.UsedLlm);
        Assert.False(report.Stats.Degraded);
        Assert.Equal(1, report.Stats.LlmInsights);
        Assert.Equal(0, report.Stats.DroppedByVerifier);
        Assert.Equal(2, report.Stats.AnalyzerInsights);
        Assert.Equal(120, report.Stats.PromptTokens);
        Assert.Equal(30, report.Stats.CompletionTokens);

        var llm = Assert.Single(report.Insights.Where(insight => insight.Engine == AnalysisRunKind.Llm));
        Assert.Equal(AnalysisKind.RootCause, llm.Kind);
        Assert.Equal(InsightSeverity.High, llm.Severity);
        Assert.Equal("fake-model", llm.ModelId);
        Assert.Equal("E1", Assert.Single(llm.Evidence).Id);
        Assert.DoesNotContain(report.Warnings, warning => warning.Contains("analysis.llm_unavailable", StringComparison.Ordinal));

        // LLM 洞察 Id 同样要稳定，否则反馈对模型结论永远命不中（F113）。
        var again = await engine.AnalyzeAsync(
            new AnalysisRequest(AnalysisKind.RootCause, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            null,
            Ct);
        var llmAgain = Assert.Single(again.Insights.Where(insight => insight.Engine == AnalysisRunKind.Llm));
        Assert.Equal(llm.Id, llmAgain.Id);
        Assert.StartsWith("an-", llmAgain.Id, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalyzeAsync_LlmEvidenceOutsideCatalog_IsDroppedByVerifier()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        using var settings = await SettingsAsync(new FakeStreamingEngine(LlmJson("E99")));
        var engine = new InsightEngine(
            new TrafficQueryService(store),
            clock: new FakeClock(BaseTime),
            synthesizer: new LlmInsightSynthesizer(settings, new FakeClock(BaseTime)));

        var report = await engine.AnalyzeAsync(
            new AnalysisRequest(AnalysisKind.Anomaly, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            null,
            Ct);

        Assert.True(report.Stats.UsedLlm);
        Assert.Equal(0, report.Stats.LlmInsights);
        Assert.Equal(1, report.Stats.DroppedByVerifier);
        Assert.DoesNotContain(report.Insights, insight => insight.Engine == AnalysisRunKind.Llm);
    }

    [Fact]
    public async Task AnalyzeAsync_LlmUnavailable_FallsBackToHeuristic()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        using var settings = await SettingsAsync(new FakeStreamingEngine(fromAi: false, error: "AI-2001"));
        var engine = new InsightEngine(
            new TrafficQueryService(store),
            clock: new FakeClock(BaseTime),
            synthesizer: new LlmInsightSynthesizer(settings, new FakeClock(BaseTime)));

        var report = await engine.AnalyzeAsync(
            new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            null,
            Ct);

        Assert.Equal(AnalysisRunKind.Heuristic, report.Engine);
        Assert.False(report.Stats.UsedLlm);
        Assert.True(report.Stats.Degraded);
        Assert.NotEmpty(report.Insights);
        Assert.Contains(report.Warnings, warning => warning.Contains("analysis.llm_unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnalyzeAsync_OfflineOnly_DoesNotCallModel()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        var fake = new FakeStreamingEngine(LlmJson("E1"));
        using var settings = await SettingsAsync(fake);
        var engine = new InsightEngine(
            new TrafficQueryService(store),
            clock: new FakeClock(BaseTime),
            synthesizer: new LlmInsightSynthesizer(settings, new FakeClock(BaseTime)));

        var report = await engine.AnalyzeAsync(
            new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId), OfflineOnly: true),
            null,
            Ct);

        Assert.Equal(AnalysisRunKind.Heuristic, report.Engine);
        Assert.Equal(0, fake.Calls);
        Assert.False(report.Stats.UsedLlm);
    }

    [Fact]
    public async Task AnalyzeStreamingAsync_WithLlm_EmitsSynthesisDeltaThenInsight()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: ServerError()));
        using var dispose = store;
        using var settings = await SettingsAsync(new FakeStreamingEngine(LlmJson("E1")));
        var engine = new InsightEngine(
            new TrafficQueryService(store),
            clock: new FakeClock(BaseTime),
            synthesizer: new LlmInsightSynthesizer(settings, new FakeClock(BaseTime)));

        var events = new List<AnalysisStreamEvent>();
        await foreach (var evt in engine.AnalyzeStreamingAsync(
            new AnalysisRequest(AnalysisKind.RootCause, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId)),
            Ct))
        {
            events.Add(evt);
        }

        Assert.Contains(events, evt => evt.Kind == AnalysisStreamEventKind.SynthesisDelta);
        Assert.Contains(events, evt => evt.Kind == AnalysisStreamEventKind.Insight);
        Assert.Equal(AnalysisStreamEventKind.Done, events[^1].Kind);
        Assert.True(events[^1].Progress!.InsightsSoFar > 0);
    }

    [Fact]
    public async Task LlmInsightSynthesizer_StrictJsonPromptAndEvidenceVerification()
    {
        using var settings = await SettingsAsync(new FakeStreamingEngine());
        var synthesizer = new LlmInsightSynthesizer(settings, new FakeClock(BaseTime));
        var catalog = new EvidenceCatalog();
        var id = catalog.Add(new EvidenceRef("", EvidenceKind.Packet, PacketId: 1, Summary: "http 包 #1"));
        var request = new AnalysisRequest(
            AnalysisKind.General,
            new AnalysisScope(AnalysisScopeKind.Packet, PacketIds: [1]),
            MaxInsights: 5);

        var prompt = LlmInsightSynthesizer.BuildPrompt(request, [], catalog, []);
        Assert.Contains("严格 JSON", prompt, StringComparison.Ordinal);
        Assert.Contains($"{id} [Packet] http 包 #1", prompt, StringComparison.Ordinal);
        Assert.Contains("最多 5 条", prompt, StringComparison.Ordinal);
        Assert.Contains("剧本：综合体检", prompt, StringComparison.Ordinal);

        var security = LlmInsightSynthesizer.BuildPrompt(
            request with { PlaybookId = "security", MaxInsights = 20 }, [], catalog, []);
        Assert.Contains("剧本：安全暴露", security, StringComparison.Ordinal);
        Assert.Contains("最多 8 条", security, StringComparison.Ordinal);

        var ok = synthesizer.Parse("```json\n" + LlmJson(id) + "\n```", request, catalog, "m");
        Assert.Null(ok.ErrorCode);
        var insight = Assert.Single(ok.Insights);
        Assert.Equal(0.8, insight.Confidence, 3);
        Assert.Equal("E1", Assert.Single(insight.Evidence).Id);
        Assert.Equal("m", insight.ModelId);

        var hallucinated = synthesizer.Parse(LlmJson("E99"), request, catalog, "m");
        Assert.Empty(hallucinated.Insights);
        Assert.Equal(1, hallucinated.DroppedByVerifier);

        var partial = synthesizer.Parse(LlmJson(id, "E99"), request, catalog, "m");
        Assert.Equal(1, partial.Downgraded);
        Assert.Equal(0.64, Assert.Single(partial.Insights).Confidence, 3);

        var outOfScope = synthesizer.Parse(
            LlmJson(id),
            request with { Scope = new AnalysisScope(AnalysisScopeKind.Packet, PacketIds: [2]) },
            catalog,
            "m");
        Assert.Empty(outOfScope.Insights);
        Assert.Equal(1, outOfScope.DroppedByVerifier);

        var broken = synthesizer.Parse("抱歉，我无法回答。", request, catalog, "m");
        Assert.Equal("analysis.llm_invalid_json", broken.ErrorCode);
    }

    [Fact]
    public async Task AnalyzeTrafficUseCase_StreamsDtos_AndPublishesInsightEvents()
    {
        var (store, engine, sessionId) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        var bus = new TypedAppEventBus();
        var published = new List<AnalysisInsightStreamed>();
        using var subscription = bus.Subscribe<AnalysisInsightStreamed>((evt, _) =>
        {
            published.Add(evt);
            return ValueTask.CompletedTask;
        });
        using var analysis = new PacketAnalysisService(engine);
        var useCase = new AnalyzeTrafficUseCase(analysis, new FilterSearchService(), new UseCaseRunner(), bus);

        var events = new List<AnalysisStreamEventDto>();
        var command = new AnalyzeTrafficCommand(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId));
        await foreach (var evt in useCase.AnalyzeStreamingAsync(command, Ct))
        {
            events.Add(evt);
        }

        Assert.Equal(AnalysisStreamEventKind.Progress, events[0].Kind);
        Assert.Equal(AnalysisStreamEventKind.Done, events[^1].Kind);
        var insights = events.Where(evt => evt.Kind == AnalysisStreamEventKind.AnalyzerInsight).ToList();
        Assert.NotEmpty(insights);
        Assert.Equal(insights.Count, published.Count);
        Assert.Equal(1, published[0].Index);
        Assert.Equal(insights[0].Insight!.Id, published[0].Insight.Id);
        Assert.Equal(insights.Count, published[^1].Index);
    }

    [Fact]
    public async Task AnalyzeTrafficUseCase_InvalidMaxInsights_ThrowsValidation()
    {
        using var analysis = new PacketAnalysisService();
        var useCase = new AnalyzeTrafficUseCase(analysis, new FilterSearchService(), new UseCaseRunner());
        var command = new AnalyzeTrafficCommand(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: 1), MaxInsights: 0);

        var ex = await CaptureAsync(useCase, command);

        Assert.Equal(ErrorKind.Validation, ex.Error.Kind);
        Assert.Equal("app.analysis.invalid_max_insights", ex.Code);
    }

    [Fact]
    public async Task AnalyzeTrafficUseCase_InvalidScopeIdsOrFilter_ThrowsValidation()
    {
        using var analysis = new PacketAnalysisService();
        var useCase = new AnalyzeTrafficUseCase(analysis, new FilterSearchService(), new UseCaseRunner());

        var missingFlowIds = await CaptureAsync(
            useCase,
            new AnalyzeTrafficCommand(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Flow)));
        Assert.Equal(ErrorKind.Validation, missingFlowIds.Error.Kind);
        Assert.Equal("app.analysis.scope_missing_ids", missingFlowIds.Code);

        var badFilter = await CaptureAsync(
            useCase,
            new AnalyzeTrafficCommand(
                AnalysisKind.General,
                new AnalysisScope(AnalysisScopeKind.FilterResult, FilterExpression: "tcp.port ==")));
        Assert.Equal("app.analysis.invalid_filter", badFilter.Code);

        var missingSession = await CaptureAsync(
            useCase,
            new AnalyzeTrafficCommand(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session)));
        Assert.Equal("app.analysis.invalid_scope", missingSession.Code);
    }

    [Fact]
    public async Task ExplainFieldAsync_MapsInsight_AndMissingPacketToNotFound()
    {
        var (store, engine, _) = await BuildAsync(Packet(1, expert: Retransmit()));
        using var dispose = store;
        using var analysis = new PacketAnalysisService(engine);
        var useCase = new AnalyzeTrafficUseCase(analysis, new FilterSearchService(), new UseCaseRunner());

        var ok = await useCase.ExplainFieldAsync(new ExplainFieldCommand(1, "tcp.analysis.flags"), Ct);

        Assert.True(ok.IsSuccess);
        Assert.Equal(AnalysisKind.FieldExplain, ok.Value!.Kind);
        Assert.Contains("tcp.analysis.flags", ok.Value.Title, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(ok.Value.Evidence);
        Assert.Equal(AnalysisRunKind.Heuristic, ok.Value.Engine);

        var missing = await useCase.ExplainFieldAsync(new ExplainFieldCommand(9999, "tcp.seq"), Ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("analysis.packet_not_found", missing.Error.Code);
    }

    [Fact]
    public async Task SubmitInsightFeedbackAsync_RecordsFeedback_AndRejectsEmptyId()
    {
        using var analysis = new PacketAnalysisService();
        var useCase = new AnalyzeTrafficUseCase(analysis, new FilterSearchService(), new UseCaseRunner());

        var ok = await useCase.SubmitInsightFeedbackAsync(new SubmitInsightFeedbackCommand("ins-1", AnalysisFeedback.Accepted, 7), Ct);

        Assert.True(ok.IsSuccess);
        Assert.Equal(AnalysisFeedback.Accepted, ok.Value);
        Assert.Equal(AnalysisFeedback.Accepted, await analysis.GetFeedbackAsync("ins-1", Ct));

        var bad = await useCase.SubmitInsightFeedbackAsync(new SubmitInsightFeedbackCommand(" ", AnalysisFeedback.Rejected), Ct);
        Assert.False(bad.IsSuccess);
        Assert.Equal(ErrorKind.Validation, bad.Error!.Kind);
        Assert.Equal("analysis.invalid_insight", bad.Error.Code);
    }

    [Fact]
    public async Task AnalyzeAsync_StableIds_AndFeedbackPrior_AdjustsConfidence()
    {
        var (store, sessionId) = await BuildStoreAsync(Packet(1, expert: Retransmit()), Packet(2, expert: Retransmit()));
        using var _ = store;
        var feedback = new InsightFeedbackStore();
        var engine = new InsightEngine(new TrafficQueryService(store), clock: new FakeClock(BaseTime), feedback: feedback);
        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId));

        var first = await engine.AnalyzeAsync(request, null, Ct);
        var insight = first.Insights[0];
        Assert.StartsWith("an-", insight.Id, StringComparison.Ordinal);

        var again = await engine.AnalyzeAsync(request, null, Ct);
        Assert.Equal(insight.Id, again.Insights.Single(item => item.Id == insight.Id).Id);

        await feedback.RecordAsync(insight.Id, sessionId, AnalysisFeedback.Accepted, Ct);
        var accepted = (await engine.AnalyzeAsync(request, null, Ct)).Insights.Single(item => item.Id == insight.Id);
        Assert.Equal(Math.Min(1, insight.Confidence + 0.1), accepted.Confidence, 6);

        await feedback.RecordAsync(insight.Id, sessionId, AnalysisFeedback.Rejected, Ct);
        var rejected = (await engine.AnalyzeAsync(request, null, Ct)).Insights.Single(item => item.Id == insight.Id);
        Assert.Equal(insight.Confidence * 0.5, rejected.Confidence, 6);
    }

    private static async Task<NetLensException> CaptureAsync(AnalyzeTrafficUseCase useCase, AnalyzeTrafficCommand command)
    {
        return await Assert.ThrowsAsync<NetLensException>(async () =>
        {
            await foreach (var _ in useCase.AnalyzeStreamingAsync(command, Ct))
            {
            }
        });
    }

    private static async Task<(InMemorySessionStore Store, long SessionId)> BuildStoreAsync(params PacketRecord[] packets)
    {
        var store = new InMemorySessionStore();
        var sessionId = await store.CreateSessionAsync("离线诊断", CaptureMode.Interface, CaptureSourceKind.RawSocket, null, Ct);
        await store.AppendPacketsAsync(
            sessionId,
            [.. packets.Select((packet, index) => packet with { SessionId = sessionId, Sequence = index + 1 })],
            Ct);
        return (store, sessionId);
    }

    private static async Task<AiProviderSettingsService> SettingsAsync(IStreamingAiEngine engine)
    {
        var directory = Path.Combine(Path.GetTempPath(), "netlens-ai-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var settings = new AiProviderSettingsService(
            Path.Combine(directory, "ai-providers.json"),
            new InMemorySecretStore(),
            NullLogSink.Instance,
            new FakeClock(BaseTime),
            engineFactory: (_, _) => engine);
        await settings.SaveProviderAsync(new AiProviderConfig("custom", "http://127.0.0.1:1234/v1", "fake-model"));
        await settings.SetActiveAsync("custom");
        return settings;
    }

    private const string LlmJsonTemplate =
        "{\"insights\":[{\"kind\":\"RootCause\",\"severity\":\"High\",\"title\":\"服务端错误集中\","
        + "\"summary\":\"500 集中在单一上游模块\",\"rootCause\":\"上游超时\",\"suggestedFix\":\"扩容上游\","
        + "\"confidence\":0.8,\"evidenceIds\":[\"{0}\"]}]}";

    private static string LlmJson(params string[] evidenceIds) =>
        LlmJsonTemplate.Replace("{0}", string.Join("\",\"", evidenceIds), StringComparison.Ordinal);

    private sealed class FakeStreamingEngine(string? json = null, bool fromAi = true, string? error = null) : IStreamingAiEngine
    {
        public int Calls { get; private set; }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(fromAi
                ? new AiAnswer(json ?? string.Empty, FromAi: true, Model: "fake-model", PromptTokens: 120, CompletionTokens: 30)
                : new AiAnswer("离线回退", FromAi: false, Model: "fake-model", ErrorCode: error));
        }

        public async IAsyncEnumerable<AiAnswerChunk> AskStreamingAsync(
            AiQuestion question,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Calls++;
            await Task.Yield();
            var text = json ?? string.Empty;
            var step = Math.Max(1, text.Length / 3);
            for (var offset = 0; offset < text.Length; offset += step)
            {
                yield return new AiAnswerChunk(text.Substring(offset, Math.Min(step, text.Length - offset)), Model: "fake-model");
            }

            yield return new AiAnswerChunk(string.Empty, IsFinal: true, ErrorCode: fromAi ? null : error, Model: "fake-model");
        }
    }

    private static async Task<(InMemorySessionStore Store, InsightEngine Engine, long SessionId)> BuildAsync(params PacketRecord[] packets)
    {
        var (store, sessionId) = await BuildStoreAsync(packets);
        return (store, new InsightEngine(new TrafficQueryService(store), clock: new FakeClock(BaseTime)), sessionId);
    }

    private static PacketRecord Packet(long id, ExpertInfo expert) => new()
    {
        Id = id,
        FlowId = 10,
        FlowKey = null,
        TopProtocol = ProtocolId.Tcp,
        AppProtocol = ProtocolId.Http1,
        Timestamp = BaseTime.AddSeconds(id),
        CapturedLength = 120,
        OriginalLength = 140,
        Direction = PacketDirection.Outbound,
        Experts = [expert],
    };

    private static ExpertInfo Retransmit() => new(
        "tcp.retransmission",
        "tcp",
        ExpertSeverity.Warn,
        "重传 3 次",
        "同序号段重复出现",
        SuggestedFilter: "tcp.analysis.flags");

    private static ExpertInfo ServerError() => new(
        "http.server_error",
        "http",
        ExpertSeverity.Error,
        "服务端错误 500",
        "后端返回 5xx",
        SuggestedFilter: "http.response.code >= 500");

    private static TrafficLineage Lineage(Guid lineageId, IReadOnlyList<RecaptureLink> links) => new(
        lineageId,
        1,
        "改包轨迹",
        RootPacketId: 1,
        RootExchangeId: null,
        ModificationStage.Planned,
        [],
        links,
        null,
        [
            new MutationRecord(
                "rule-1",
                "改 Host",
                BaseTime,
                MutationPlane.RawPacket,
                140,
                140,
                "Host 由 a.example 改为 b.example",
                ReadOnlyMemory<byte>.Empty,
                ReadOnlyMemory<byte>.Empty,
                ResultPacketId: 1),
        ],
        BaseTime,
        BaseTime);

    private static RecaptureLink Link(Guid lineageId, double confidence) => new(
        1,
        lineageId,
        1,
        null,
        new ReCapturedRef(RecaptureTarget.ModifiedPacket, 2, null, null),
        confidence,
        false,
        [],
        TimeSpan.FromMilliseconds(8),
        true,
        BaseTime);

    private sealed class EmptyServices : IServiceProvider
    {
        public static EmptyServices Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
