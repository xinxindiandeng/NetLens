namespace NetLens.Services.Tests;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Analysis;
using Xunit;

/// <summary>包分析服务门面（§12 / §12.5）：空范围短路、并发排队、超时回退、缓存、字段解释、改包影响与反馈。</summary>
public sealed class PacketAnalysisServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset BaseTime = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Options_EffectiveDefaultsAndOverrides()
    {
        var defaults = new PacketAnalysisOptions();
        Assert.Equal(2, defaults.MaxConcurrentAnalyses);
        Assert.Equal(TimeSpan.FromSeconds(5), defaults.EffectiveOfflineTimeout);
        Assert.Equal(TimeSpan.FromSeconds(45), defaults.EffectiveLlmTimeout);
        Assert.Equal(TimeSpan.FromSeconds(120), defaults.EffectiveMaxTimeout);
        Assert.Equal(TimeSpan.FromMinutes(10), defaults.EffectiveCacheTtl);
        Assert.Equal(256, defaults.CacheCapacity);

        var custom = new PacketAnalysisOptions(
            MaxConcurrentAnalyses: 4,
            OfflineTimeout: TimeSpan.FromSeconds(2),
            LlmTimeout: TimeSpan.FromSeconds(20),
            MaxTimeout: TimeSpan.FromSeconds(60),
            CacheCapacity: 8,
            CacheTtl: TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(2), custom.EffectiveOfflineTimeout);
        Assert.Equal(TimeSpan.FromSeconds(20), custom.EffectiveLlmTimeout);
        Assert.Equal(TimeSpan.FromSeconds(60), custom.EffectiveMaxTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), custom.EffectiveCacheTtl);
        using var service = new PacketAnalysisService(options: custom);
        Assert.Same(custom, service.Options);
    }

    [Fact]
    public async Task AnalyzeAsync_ValidationAndNoEngine_Throws()
    {
        using var service = new PacketAnalysisService();
        var valid = Request(AnalysisKind.General, [1]);

        var unavailable = await Assert.ThrowsAsync<NetLensException>(() => service.AnalyzeAsync(valid, null, Ct));
        Assert.Equal("analysis.engine_unavailable", unavailable.Error.Code);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error.Kind);
        Assert.Contains("InsightEngine", unavailable.Error.Hint ?? string.Empty, StringComparison.Ordinal);

        var badInsights = await Assert.ThrowsAsync<NetLensException>(() =>
            service.AnalyzeAsync(valid with { MaxInsights = 0 }, null, Ct));
        Assert.Equal("analysis.invalid_request", badInsights.Error.Code);
        Assert.Equal(ErrorKind.Validation, badInsights.Error.Kind);

        var nullScope = await Assert.ThrowsAsync<NetLensException>(() =>
            service.AnalyzeAsync(valid with { Scope = null! }, null, Ct));
        Assert.Equal("analysis.invalid_request", nullScope.Error.Code);

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.AnalyzeAsync(null!, null, Ct));

        var badPacket = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainFieldAsync(0, "http.host", null, Ct));
        Assert.Equal("analysis.invalid_packet", badPacket.Error.Code);
        var badField = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainFieldAsync(1, "   ", null, Ct));
        Assert.Equal("analysis.invalid_field", badField.Error.Code);
        var noEngineField = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainFieldAsync(1, "http.host", null, Ct));
        Assert.Equal("analysis.engine_unavailable", noEngineField.Error.Code);
        Assert.Equal(ErrorKind.Unsupported, noEngineField.Error.Kind);

        var emptyLineage = await Assert.ThrowsAsync<NetLensException>(() => service.AnalyzeModificationImpactAsync(Guid.Empty, Ct));
        Assert.Equal("analysis.invalid_lineage", emptyLineage.Error.Code);
        var noLineage = await Assert.ThrowsAsync<NetLensException>(() => service.AnalyzeModificationImpactAsync(Guid.NewGuid(), Ct));
        Assert.Equal("analysis.lineage_unavailable", noLineage.Error.Code);
        Assert.Equal(ErrorKind.Unsupported, noLineage.Error.Kind);

        var lineage = new InMemoryLineageStore();
        using var withLineage = new PacketAnalysisService(lineage: lineage);
        var noEngineImpact = await Assert.ThrowsAsync<NetLensException>(() =>
            withLineage.AnalyzeModificationImpactAsync(Guid.NewGuid(), Ct));
        Assert.Equal("analysis.engine_unavailable", noEngineImpact.Error.Code);
    }

    [Fact]
    public async Task AnalyzeAsync_EmptyScope_ReturnsDegradedEmptyReport()
    {
        var clock = new FakeClock(BaseTime);
        var engine = new StubInsightEngine();
        var log = new CollectingLogSink();
        using var service = new PacketAnalysisService(engine, log: log, clock: clock);
        var progress = new SyncProgress<AnalysisProgress>();

        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.SelectedPackets));
        var report = await service.AnalyzeAsync(request, progress, Ct);

        Assert.True(report.Id > 0);
        Assert.Null(report.SessionId);
        Assert.Empty(report.Insights);
        Assert.Equal("analysis_empty_scope", Assert.Single(report.Warnings));
        Assert.Equal(AnalysisRunKind.OfflineFallback, report.Engine);
        Assert.True(report.Stats.Degraded);
        Assert.False(report.Stats.UsedLlm);
        Assert.Equal(BaseTime, report.At);
        Assert.Equal(0, engine.AnalyzeCalls);
        var emptyProgress = Assert.Single(progress.Reports);
        Assert.Equal("EmptyScope", emptyProgress.Stage);
        Assert.Equal(100, emptyProgress.Percent);
        Assert.True(log.HasEvent(LogEvents.AnalysisScopeEmpty));
        Assert.False(log.HasEvent(LogEvents.AnalysisStarted));

        var sessionRequest = new AnalysisRequest(
            AnalysisKind.SessionSummary,
            new AnalysisScope(AnalysisScopeKind.Session, SessionId: 3));
        var sessionReport = await service.AnalyzeAsync(sessionRequest, null, Ct);
        Assert.NotNull(sessionReport);
        Assert.Equal(1, engine.AnalyzeCalls);
        Assert.Equal(3, engine.LastRequest!.Scope.SessionId);
    }

    [Fact]
    public async Task AnalyzeAsync_NormalizesCachesAndPublishesEvent()
    {
        var clock = new FakeClock(BaseTime);
        var insight = Insight("ins-1");
        var engine = new StubInsightEngine
        {
            OnAnalyze = (request, _, _) => ValueTask.FromResult(new AnalysisReport(
                0,
                null,
                request,
                [insight],
                [],
                AnalysisRunKind.Hybrid,
                new AnalysisStats(InputPackets: 2, UsedLlm: true),
                BaseTime)),
        };
        var bus = new TypedAppEventBus();
        var events = new List<AnalysisCompleted>();
        using var subscription = bus.Subscribe<AnalysisCompleted>((evt, _) =>
        {
            events.Add(evt);
            return ValueTask.CompletedTask;
        });
        var log = new CollectingLogSink();
        using var service = new PacketAnalysisService(engine, bus: bus, log: log, clock: clock);
        var progress = new SyncProgress<AnalysisProgress>();
        var request = new AnalysisRequest(
            AnalysisKind.Anomaly,
            new AnalysisScope(AnalysisScopeKind.SelectedPackets, SessionId: 11, PacketIds: [1, 2]));

        var first = await service.AnalyzeAsync(request, progress, Ct);

        Assert.True(first.Id > 0);
        Assert.Equal(11, first.SessionId);
        Assert.Same(request, first.Request);
        Assert.Single(first.Insights);
        Assert.Empty(first.Warnings);
        Assert.Equal(AnalysisRunKind.Hybrid, first.Engine);
        Assert.True(first.Stats.UsedLlm);
        Assert.Equal(0, first.Stats.CacheHits);
        Assert.True(first.Stats.ElapsedMs >= 0);
        Assert.Equal(1, engine.AnalyzeCalls);
        Assert.Equal("Analyzing", progress.Reports[0].Stage);
        Assert.Equal("Done", progress.Reports[^1].Stage);
        Assert.Equal(100, progress.Reports[^1].Percent);
        Assert.Equal(1, progress.Reports[^1].InsightsSoFar);
        Assert.True(log.HasEvent(LogEvents.AnalysisStarted));
        Assert.True(log.HasEvent(LogEvents.AnalysisCompleted));
        var published = Assert.Single(events);
        Assert.Equal(first.Id, published.ReportId);
        Assert.Equal(11, published.SessionId);
        Assert.Equal(AnalysisKind.Anomaly, published.Kind);
        Assert.Equal(1, published.InsightCount);
        Assert.True(published.UsedLlm);
        Assert.Equal(first.Stats.ElapsedMs, published.ElapsedMs);
        Assert.Equal(BaseTime, published.At);

        var second = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal(1, engine.AnalyzeCalls);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, second.Stats.CacheHits);
        Assert.True(second.Stats.ElapsedMs >= 0);
        Assert.Single(events);

        var different = await service.AnalyzeAsync(
            request with { Scope = request.Scope with { PacketIds = [1, 2, 3] } },
            null,
            Ct);
        Assert.Equal(2, engine.AnalyzeCalls);
        Assert.Equal(first.Id + 1, different.Id);
        Assert.Equal(2, events.Count);

        var impact = new AnalysisRequest(
            AnalysisKind.ModificationImpact,
            new AnalysisScope(AnalysisScopeKind.SelectedPackets, PacketIds: [7]));
        var impactFirst = await service.AnalyzeAsync(impact, null, Ct);
        var impactSecond = await service.AnalyzeAsync(impact, null, Ct);
        Assert.Equal(4, engine.AnalyzeCalls);
        Assert.Equal(0, impactSecond.Stats.CacheHits);
        Assert.Equal(impactFirst.Id + 1, impactSecond.Id);
    }

    [Fact]
    public async Task AnalyzeAsync_RespectsConcurrencyLimit_AndReportsQueued()
    {
        var clock = new FakeClock(BaseTime);
        var engine = new GatedInsightEngine();
        using var service = new PacketAnalysisService(
            engine,
            options: new PacketAnalysisOptions(MaxConcurrentAnalyses: 1),
            clock: clock);
        var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new SyncProgress<AnalysisProgress>
        {
            OnReport = item =>
            {
                if (item.Stage == "Queued")
                {
                    queued.TrySetResult();
                }
            },
        };

        var firstTask = service.AnalyzeAsync(Request(AnalysisKind.General, [1]), null, Ct);
        await engine.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        var secondTask = service.AnalyzeAsync(Request(AnalysisKind.General, [2]), progress, Ct);
        await queued.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        engine.Release.TrySetResult();
        var reports = await Task.WhenAll(firstTask, secondTask);

        Assert.Equal(2, reports.Length);
        Assert.NotEqual(reports[0].Id, reports[1].Id);
        Assert.Equal(2, engine.Calls);
        Assert.Equal(["Queued", "Analyzing", "Done"], progress.Reports.Select(item => item.Stage).ToArray());
    }

    [Fact]
    public async Task AnalyzeAsync_Timeout_FallsBackToEmptyReport_AndLogsWarning()
    {
        var clock = new FakeClock(BaseTime);
        var wasCancelled = false;
        var engine = new StubInsightEngine
        {
            OnAnalyze = async (request, _, ct) =>
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    throw;
                }

                return new AnalysisReport(0, null, request, [], [], AnalysisRunKind.Heuristic, new AnalysisStats(), BaseTime);
            },
        };
        var log = new CollectingLogSink();
        var bus = new TypedAppEventBus();
        var events = new List<AnalysisCompleted>();
        using var subscription = bus.Subscribe<AnalysisCompleted>((evt, _) =>
        {
            events.Add(evt);
            return ValueTask.CompletedTask;
        });
        using var service = new PacketAnalysisService(
            engine,
            bus: bus,
            options: new PacketAnalysisOptions(OfflineTimeout: TimeSpan.FromMilliseconds(30)),
            log: log,
            clock: clock);
        var progress = new SyncProgress<AnalysisProgress>();
        var request = Request(AnalysisKind.ProtocolError, [1], offline: true);

        var report = await service.AnalyzeAsync(request, progress, Ct);

        Assert.True(report.Id > 0);
        Assert.Empty(report.Insights);
        Assert.Equal("analysis_timeout", Assert.Single(report.Warnings));
        Assert.Equal(AnalysisRunKind.OfflineFallback, report.Engine);
        Assert.True(report.Stats.Degraded);
        Assert.True(wasCancelled);
        Assert.Equal(1, engine.AnalyzeCalls);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.AnalysisLlmFailed && entry.Level == LogLevel.Warn);
        Assert.Equal("Done", progress.Reports[^1].Stage);
        Assert.Empty(events);

        var second = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal("analysis_timeout", Assert.Single(second.Warnings));
        Assert.Equal(2, engine.AnalyzeCalls);
    }

    [Fact]
    public async Task AnalyzeStreamingAsync_ForwardsEngineEvents_AndThrowsWithoutEngine()
    {
        var engine = new StubInsightEngine
        {
            StreamEvents =
            [
                new AnalysisStreamEvent(AnalysisStreamEventKind.Progress, Progress: new AnalysisProgress("分析中", 50)),
                new AnalysisStreamEvent(AnalysisStreamEventKind.Done, Text: "完成"),
            ],
        };
        using var service = new PacketAnalysisService(engine);
        var request = Request(AnalysisKind.General, [1]);

        var events = await CollectAsync(service.AnalyzeStreamingAsync(request, Ct));

        Assert.Equal(2, events.Count);
        Assert.Equal(AnalysisStreamEventKind.Progress, events[0].Kind);
        Assert.Equal(50, events[0].Progress!.Percent);
        Assert.Equal(AnalysisStreamEventKind.Done, events[1].Kind);
        Assert.Equal("完成", events[1].Text);

        using var withoutEngine = new PacketAnalysisService();
        var unavailable = await Assert.ThrowsAsync<NetLensException>(() =>
            CollectAsync(withoutEngine.AnalyzeStreamingAsync(request, Ct)));
        Assert.Equal("analysis.engine_unavailable", unavailable.Error.Code);
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            CollectAsync(withoutEngine.AnalyzeStreamingAsync(null!, Ct)));
    }

    [Fact]
    public async Task ExplainFieldAsync_DelegatesToEngine_AndValidates()
    {
        var insight = Insight("field-insight");
        var engine = new StubInsightEngine
        {
            OnExplain = (_, _, _, _) => Task.FromResult(insight),
        };
        using var service = new PacketAnalysisService(engine);

        var explained = await service.ExplainFieldAsync(5, "  http.host  ", new AiRunOptions(OfflineOnly: true), Ct);

        Assert.Equal("field-insight", explained.Id);
        Assert.Equal(1, engine.ExplainCalls);
        Assert.Equal(5, engine.LastExplain!.Value.PacketId);
        Assert.Equal("http.host", engine.LastExplain.Value.FilterName);
        Assert.True(engine.LastExplain.Value.Options.OfflineOnly);

        await service.ExplainFieldAsync(6, "tls.sni", null, Ct);
        Assert.Equal(6, engine.LastExplain!.Value.PacketId);
        Assert.Equal("tls.sni", engine.LastExplain.Value.FilterName);
        Assert.False(engine.LastExplain.Value.Options.OfflineOnly);

        var badPacket = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainFieldAsync(0, "http.host", null, Ct));
        Assert.Equal("analysis.invalid_packet", badPacket.Error.Code);
        var badField = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainFieldAsync(1, "  ", null, Ct));
        Assert.Equal("analysis.invalid_field", badField.Error.Code);
    }

    [Fact]
    public async Task AnalyzeModificationImpactAsync_VerifiesPersistsInsights_AndLogs()
    {
        var clock = new FakeClock(BaseTime);
        var lineageId = Guid.NewGuid();
        var lineage = new InMemoryLineageStore(clock);
        await lineage.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: 42), Ct);
        var insight = Insight("ins-impact");
        var engine = new StubInsightEngine
        {
            OnVerify = (id, _, _, _) => ValueTask.FromResult(new RecaptureVerification(
                id,
                RecaptureVerdict.AppliedAsIntended,
                0.98,
                [],
                ["E1"],
                "按预期生效",
                BaseTime,
                [insight])),
        };
        var log = new CollectingLogSink();
        using var service = new PacketAnalysisService(engine, lineage: lineage, log: log, clock: clock);

        var verification = await service.AnalyzeModificationImpactAsync(lineageId, Ct);

        Assert.Equal(RecaptureVerdict.AppliedAsIntended, verification.Verdict);
        Assert.Equal("ins-impact", Assert.Single(verification.Insights!).Id);
        Assert.Equal(1, engine.VerifyCalls);
        Assert.NotNull(engine.LastVerifiedLineage);
        Assert.Equal(lineageId, engine.LastVerifiedLineage!.Id);
        Assert.Equal(42, engine.LastVerifiedLineage.SessionId);
        Assert.NotNull(engine.LastServices);
        var stored = Assert.Single(await lineage.LoadInsightsAsync(42, 10, Ct));
        Assert.Equal("ins-impact", stored.Id);
        Assert.True(log.HasEvent(LogEvents.AnalysisCompleted));

        var missing = await Assert.ThrowsAsync<NetLensException>(() =>
            service.AnalyzeModificationImpactAsync(Guid.NewGuid(), Ct));
        Assert.Equal("analysis.lineage_not_found", missing.Error.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);
        Assert.Equal(1, engine.VerifyCalls);

        var empty = await Assert.ThrowsAsync<NetLensException>(() => service.AnalyzeModificationImpactAsync(Guid.Empty, Ct));
        Assert.Equal("analysis.invalid_lineage", empty.Error.Code);
    }

    [Fact]
    public async Task Feedback_RecordsAndQueriesLatest_WithValidation()
    {
        using var service = new PacketAnalysisService();
        var invalid = await Assert.ThrowsAsync<NetLensException>(() =>
            service.RecordFeedbackAsync("  ", 7, AnalysisFeedback.Accepted, Ct));
        Assert.Equal("analysis.invalid_insight", invalid.Error.Code);
        Assert.Equal(ErrorKind.Validation, invalid.Error.Kind);

        Assert.Null(await service.GetFeedbackAsync("ins-1", Ct));
        await service.RecordFeedbackAsync("ins-1", 7, AnalysisFeedback.Accepted, Ct);
        Assert.Equal(AnalysisFeedback.Accepted, await service.GetFeedbackAsync("ins-1", Ct));
        await service.RecordFeedbackAsync("ins-1", 7, AnalysisFeedback.FalsePositive, Ct);
        Assert.Equal(AnalysisFeedback.FalsePositive, await service.GetFeedbackAsync("ins-1", Ct));
        Assert.Equal(2, (await service.Feedback.ListAsync("ins-1", Ct)).Count);
        Assert.Equal(1, service.Feedback.Count);
        Assert.Null(await service.GetFeedbackAsync("ins-other", Ct));
    }

    [Fact]
    public async Task Cache_InvalidatesOnSessionPacketGrowth_AndByPacketId()
    {
        var clock = new FakeClock(BaseTime);
        var engine = new StubInsightEngine
        {
            OnAnalyze = (request, _, _) => ValueTask.FromResult(new AnalysisReport(
                0,
                request.Scope.SessionId,
                request,
                [Insight("ins-1")],
                [],
                AnalysisRunKind.AnalyzerOnly,
                new AnalysisStats(InputPackets: 1),
                BaseTime)),
        };
        var store = new InMemorySessionStore();
        var sessionId = await store.CreateSessionAsync("缓存失效", CaptureMode.Interface, CaptureSourceKind.RawSocket, null, Ct);
        await store.AppendPacketsAsync(sessionId, [Packet(1, sessionId)], Ct);
        using var service = new PacketAnalysisService(engine, clock: clock, store: store);
        var request = new AnalysisRequest(AnalysisKind.General, new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId));

        var first = await service.AnalyzeAsync(request, null, Ct);
        var second = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal(1, engine.AnalyzeCalls);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, second.Stats.CacheHits);

        await store.AppendPacketsAsync(sessionId, [Packet(2, sessionId)], Ct);
        var third = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal(2, engine.AnalyzeCalls);
        Assert.NotEqual(second.Id, third.Id);
        Assert.Equal(0, third.Stats.CacheHits);

        Assert.Equal(1, service.InvalidatePacket(1));
        Assert.Equal(0, service.InvalidatePacket(999));
        var fourth = await service.AnalyzeAsync(request, null, Ct);
        Assert.Equal(3, engine.AnalyzeCalls);
        Assert.Equal(0, fourth.Stats.CacheHits);
    }

    private static PacketRecord Packet(long id, long sessionId) => new()
    {
        Id = id,
        SessionId = sessionId,
        Sequence = id,
        FlowId = 10,
        Timestamp = BaseTime.AddSeconds(id),
        CapturedLength = 60,
        OriginalLength = 60,
        Direction = PacketDirection.Outbound,
    };

    private static AnalysisRequest Request(AnalysisKind kind, long[] packetIds, bool offline = false) =>
        new(
            kind,
            new AnalysisScope(AnalysisScopeKind.SelectedPackets, PacketIds: packetIds),
            OfflineOnly: offline);

    private static AnalysisInsight Insight(string id) =>
        new(
            id,
            AnalysisKind.Anomaly,
            InsightSeverity.Medium,
            "标题",
            "摘要",
            null,
            null,
            [new EvidenceRef("E1", EvidenceKind.Packet, PacketId: 1, Summary: "证据")],
            0.8,
            ["tag"],
            null,
            AnalysisRunKind.AnalyzerOnly,
            null,
            BaseTime);

    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        var items = new List<T>();
        await foreach (var item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Reports { get; } = [];

        public Action<T>? OnReport { get; set; }

        public void Report(T value)
        {
            Reports.Add(value);
            OnReport?.Invoke(value);
        }
    }

    private sealed class StubInsightEngine : IInsightEngine
    {
        public int AnalyzeCalls { get; private set; }

        public int ExplainCalls { get; private set; }

        public int VerifyCalls { get; private set; }

        public AnalysisRequest? LastRequest { get; private set; }

        public (long PacketId, string FilterName, AiRunOptions Options)? LastExplain { get; private set; }

        public TrafficLineage? LastVerifiedLineage { get; private set; }

        public IServiceProvider? LastServices { get; private set; }

        public Func<AnalysisRequest, IProgress<AnalysisProgress>?, CancellationToken, ValueTask<AnalysisReport>>? OnAnalyze { get; init; }

        public Func<long, string, AiRunOptions, CancellationToken, Task<AnalysisInsight>>? OnExplain { get; init; }

        public Func<Guid, TrafficLineage, IServiceProvider, CancellationToken, ValueTask<RecaptureVerification>>? OnVerify { get; init; }

        public IReadOnlyList<AnalysisStreamEvent>? StreamEvents { get; init; }

        public ValueTask<AnalysisReport> AnalyzeAsync(
            AnalysisRequest request,
            IProgress<AnalysisProgress>? progress,
            CancellationToken ct)
        {
            AnalyzeCalls++;
            LastRequest = request;
            ct.ThrowIfCancellationRequested();
            if (OnAnalyze is not null)
            {
                return OnAnalyze(request, progress, ct);
            }

            return ValueTask.FromResult(new AnalysisReport(
                0,
                request.Scope.SessionId,
                request,
                [],
                [],
                AnalysisRunKind.AnalyzerOnly,
                new AnalysisStats(),
                BaseTime));
        }

        public async IAsyncEnumerable<AnalysisStreamEvent> AnalyzeStreamingAsync(
            AnalysisRequest request,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            foreach (var evt in StreamEvents ?? [])
            {
                ct.ThrowIfCancellationRequested();
                yield return evt;
            }
        }

        public Task<AnalysisInsight> ExplainFieldAsync(
            long packetId,
            string filterName,
            AiRunOptions options,
            CancellationToken ct)
        {
            ExplainCalls++;
            LastExplain = (packetId, filterName, options);
            ct.ThrowIfCancellationRequested();
            return OnExplain is null ? Task.FromResult(Insight("field-default")) : OnExplain(packetId, filterName, options, ct);
        }

        public ValueTask<RecaptureVerification> VerifyModificationAsync(
            Guid lineageId,
            TrafficLineage lineage,
            IServiceProvider services,
            CancellationToken ct)
        {
            VerifyCalls++;
            LastVerifiedLineage = lineage;
            LastServices = services;
            ct.ThrowIfCancellationRequested();
            if (OnVerify is not null)
            {
                return OnVerify(lineageId, lineage, services, ct);
            }

            return ValueTask.FromResult(new RecaptureVerification(
                lineageId,
                RecaptureVerdict.NoResponse,
                0,
                [],
                [],
                "默认结论",
                BaseTime));
        }
    }

    private sealed class GatedInsightEngine : IInsightEngine
    {
        private int _calls;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        public async ValueTask<AnalysisReport> AnalyzeAsync(
            AnalysisRequest request,
            IProgress<AnalysisProgress>? progress,
            CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            return new AnalysisReport(
                0,
                request.Scope.SessionId,
                request,
                [],
                [],
                AnalysisRunKind.Heuristic,
                new AnalysisStats(),
                BaseTime);
        }

        public async IAsyncEnumerable<AnalysisStreamEvent> AnalyzeStreamingAsync(
            AnalysisRequest request,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield break;
        }

        public Task<AnalysisInsight> ExplainFieldAsync(long packetId, string filterName, AiRunOptions options, CancellationToken ct) =>
            Task.FromResult(Insight("gated"));

        public ValueTask<RecaptureVerification> VerifyModificationAsync(
            Guid lineageId,
            TrafficLineage lineage,
            IServiceProvider services,
            CancellationToken ct) =>
            ValueTask.FromResult(new RecaptureVerification(
                lineageId,
                RecaptureVerdict.NoResponse,
                0,
                [],
                [],
                "默认结论",
                BaseTime));
    }
}
