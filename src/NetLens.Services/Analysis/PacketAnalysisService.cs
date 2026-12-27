namespace NetLens.Services.Analysis;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>包分析服务选项（默认值与主文档 §12.5 一致）。</summary>
/// <param name="MaxConcurrentAnalyses">同时进行的分析任务上限（含排队观察）。</param>
/// <param name="OfflineTimeout">离线分析整体超时（可空，默认 5 秒）。</param>
/// <param name="LlmTimeout">含 LLM 的分析超时（可空，默认 45 秒）。</param>
/// <param name="MaxTimeout">超时上限（可空，默认 120 秒，覆盖更大的请求预算）。</param>
/// <param name="CacheCapacity">报告缓存条数上限。</param>
/// <param name="CacheTtl">报告缓存有效期（可空，默认 10 分钟）。</param>
public sealed record PacketAnalysisOptions(
    int MaxConcurrentAnalyses = 2,
    TimeSpan? OfflineTimeout = null,
    TimeSpan? LlmTimeout = null,
    TimeSpan? MaxTimeout = null,
    int CacheCapacity = 256,
    TimeSpan? CacheTtl = null)
{
    /// <summary>生效的离线超时。</summary>
    public TimeSpan EffectiveOfflineTimeout => OfflineTimeout ?? TimeSpan.FromSeconds(5);

    /// <summary>生效的含 LLM 超时。</summary>
    public TimeSpan EffectiveLlmTimeout => LlmTimeout ?? TimeSpan.FromSeconds(45);

    /// <summary>生效的超时上限。</summary>
    public TimeSpan EffectiveMaxTimeout => MaxTimeout ?? TimeSpan.FromSeconds(120);

    /// <summary>生效的缓存有效期。</summary>
    public TimeSpan EffectiveCacheTtl => CacheTtl ?? TimeSpan.FromMinutes(10);
}

/// <summary>
/// 包分析服务门面（§5 / §12.5）：范围归一与空范围短路、并发上限（默认 2，超出排队并回报
/// <c>Queued</c>）、超时控制（离线 5s / 含 LLM 45s，上限 120s，超时返回空报告 + <c>analysis_timeout</c>
/// 警告并回退离线）、报告缓存（键 = 请求摘要，失效 = TTL + 会话包数变化 + 按包 Id 精确失效）、字段解释、改包影响分析与反馈落库。
/// 具体分析由模块 <c>NetLens.Modules.Ai</c> 的 <see cref="IInsightEngine"/> 执行；未注入引擎时返回
/// <see cref="ErrorKind.Unsupported"/>，不伪造分析结果。
/// </summary>
public sealed class PacketAnalysisService : IDisposable
{
    private const string Category = "NetLens.Services.Analysis.PacketAnalysisService";

    private readonly IInsightEngine? _engine;
    private readonly ILineageStore? _lineage;
    private readonly IAppEventBus? _bus;
    private readonly IServiceProvider? _services;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly ISessionStore? _store;
    private readonly PacketAnalysisOptions _options;
    private readonly SemaphoreSlim _gate;
    private readonly InsightFeedbackStore _feedback;
    private readonly Dictionary<ulong, CacheEntry> _cache = [];
    private readonly object _cacheGate = new();
    private long _nextReportId;

    /// <summary>构造包分析服务门面。</summary>
    /// <param name="engine">分析引擎（可空；空时分析方法返回 <c>Unsupported</c>）。</param>
    /// <param name="lineage">轨迹存储（可空；改包影响分析需要）。</param>
    /// <param name="bus">应用事件总线（可空；有则发布 <see cref="AnalysisCompleted"/>）。</param>
    /// <param name="services">透传给引擎的宿主服务（可空）。</param>
    /// <param name="options">服务选项（可空，用默认值）。</param>
    /// <param name="log">日志接收器（可空，缺省空日志）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    /// <param name="store">会话存储（可空；注入后缓存按会话包数变化自动失效，空时只按 TTL）。</param>
    /// <param name="feedback">洞察反馈存储（可空，缺省新建；与引擎共用同一实例时反馈才影响排序先验）。</param>
    public PacketAnalysisService(
        IInsightEngine? engine = null,
        ILineageStore? lineage = null,
        IAppEventBus? bus = null,
        IServiceProvider? services = null,
        PacketAnalysisOptions? options = null,
        ILogSink? log = null,
        IClock? clock = null,
        ISessionStore? store = null,
        InsightFeedbackStore? feedback = null)
    {
        _engine = engine;
        _lineage = lineage;
        _bus = bus;
        _services = services;
        _options = options ?? new PacketAnalysisOptions();
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _store = store;
        _feedback = feedback ?? new InsightFeedbackStore();
        _gate = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentAnalyses), Math.Max(1, _options.MaxConcurrentAnalyses));
    }

    /// <summary>服务选项。</summary>
    public PacketAnalysisOptions Options => _options;

    /// <summary>释放并发信号量。</summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>反馈存储。</summary>
    public InsightFeedbackStore Feedback => _feedback;

    /// <summary>
    /// 执行一次分析：空范围直接返回空报告；命中缓存直接返回（<c>CacheHits</c> 递增）；
    /// 超出并发上限时先回报 <c>Queued</c> 再排队；超时返回空报告 + <c>analysis_timeout</c> 警告。
    /// </summary>
    /// <param name="request">分析请求。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AnalysisReport> AnalyzeAsync(
        AnalysisRequest request,
        IProgress<AnalysisProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.MaxInsights <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_request", "MaxInsights 必须大于 0。"));
        }

        if (request.Scope is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_request", "分析范围不能为空。"));
        }

        if (_engine is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Unsupported,
                "analysis.engine_unavailable",
                "包分析引擎未加载。",
                Hint: "启用 Modules.Ai 的 InsightEngine 后可用；当前可改用离线启发式诊断。"));
        }

        var started = Stopwatch.StartNew();
        if (IsEmptyScope(request.Scope))
        {
            progress?.Report(new AnalysisProgress("EmptyScope", 100));
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.AnalysisScopeEmpty, $"分析范围为空，返回空报告：{request.Kind}（{request.Scope.Kind}）。"));
            return BuildEmptyReport(request, started.ElapsedMilliseconds, "analysis_empty_scope");
        }

        var now = _clock.UtcNow;
        var key = ComputeKey(request);
        CacheEntry? cached;
        lock (_cacheGate)
        {
            _cache.TryGetValue(key, out cached);
        }

        if (cached is not null)
        {
            if (await IsCacheFreshAsync(cached, now, ct).ConfigureAwait(false))
            {
                var cachedStats = cached.Report.Stats with
                {
                    CacheHits = cached.Report.Stats.CacheHits + 1,
                    ElapsedMs = started.ElapsedMilliseconds,
                };
                return cached.Report with { Stats = cachedStats };
            }

            lock (_cacheGate)
            {
                _cache.Remove(key);
            }
        }

        var queued = await _gate.WaitAsync(0, ct).ConfigureAwait(false);
        if (!queued)
        {
            progress?.Report(new AnalysisProgress("Queued", 0));
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            progress?.Report(new AnalysisProgress("Analyzing", 10));
            var sessionPackets = await CountSessionPacketsAsync(request.Scope.SessionId, ct).ConfigureAwait(false);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.AnalysisStarted, $"包分析开始：{request.Kind}（范围 {request.Scope.Kind}）。"));

            var offline = request.OfflineOnly || request.Run?.OfflineOnly == true;
            var timeout = request.TimeBudget ?? (offline ? _options.EffectiveOfflineTimeout : _options.EffectiveLlmTimeout);
            var max = _options.EffectiveMaxTimeout;
            if (timeout > max)
            {
                timeout = max;
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout);
            AnalysisReport report;
            try
            {
                report = await _engine.AnalyzeAsync(request, progress, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                started.Stop();
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.AnalysisLlmFailed, $"分析超时（{timeout.TotalMilliseconds:F0} ms），已回退离线空报告。"));
                progress?.Report(new AnalysisProgress("Done", 100));
                return BuildEmptyReport(request, started.ElapsedMilliseconds, "analysis_timeout");
            }

            started.Stop();
            var elapsedMs = started.ElapsedMilliseconds;
            var stats = report.Stats with { ElapsedMs = elapsedMs };
            var reportId = report.Id != 0 ? report.Id : Interlocked.Increment(ref _nextReportId);
            var normalized = report with
            {
                Id = reportId,
                SessionId = report.SessionId ?? request.Scope.SessionId,
                Insights = report.Insights,
                Warnings = report.Warnings,
                Stats = stats,
            };

            PutCache(key, normalized, now.Add(_options.EffectiveCacheTtl), request, sessionPackets);
            progress?.Report(new AnalysisProgress("Done", 100, normalized.Insights.Count));
            if (stats.DroppedByVerifier > 0)
            {
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Warn,
                    Category,
                    LogEvents.InsightDropped,
                    $"证据校验剔除 {stats.DroppedByVerifier} 条无有效证据的洞察（仅计数）。"));
            }
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                Category,
                LogEvents.AnalysisCompleted,
                $"包分析完成：{request.Kind}，洞察 {normalized.Insights.Count} 条，耗时 {elapsedMs}ms，引擎 {normalized.Engine}"
                + (stats.UsedLlm ? $"，token {stats.PromptTokens}/{stats.CompletionTokens}。" : "。")));
            await PublishCompletedAsync(normalized, elapsedMs).ConfigureAwait(false);
            return normalized;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>流式分析：直接转发引擎事件；未注入引擎时返回 <c>Unsupported</c>。</summary>
    /// <param name="request">分析请求。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<AnalysisStreamEvent> AnalyzeStreamingAsync(
        AnalysisRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_engine is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "analysis.engine_unavailable", "包分析引擎未加载。"));
        }

        await foreach (var evt in _engine.AnalyzeStreamingAsync(request, ct).WithCancellation(ct).ConfigureAwait(false))
        {
            yield return evt;
        }
    }

    /// <summary>解释某包某字段；引擎未注入返回 <c>Unsupported</c>，参数非法返回 <c>Validation</c>。</summary>
    /// <param name="packetId">包 Id。</param>
    /// <param name="filterName">字段过滤名。</param>
    /// <param name="options">运行选项（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AnalysisInsight> ExplainFieldAsync(
        long packetId,
        string filterName,
        AiRunOptions? options = null,
        CancellationToken ct = default)
    {
        if (packetId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_packet", "包 Id 必须大于 0。"));
        }

        if (string.IsNullOrWhiteSpace(filterName))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_field", "字段名不能为空。"));
        }

        if (_engine is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "analysis.engine_unavailable", "包分析引擎未加载。"));
        }

        return await _engine.ExplainFieldAsync(packetId, filterName.Trim(), options ?? new AiRunOptions(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 改包影响分析：经 <see cref="ILineageStore"/> 取轨迹 → 引擎校验 → 有洞察时回写
    /// <see cref="ILineageStore.SaveInsightsAsync"/>。轨迹不存在返回 <c>NotFound</c>。
    /// </summary>
    /// <param name="lineageId">轨迹 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<RecaptureVerification> AnalyzeModificationImpactAsync(Guid lineageId, CancellationToken ct = default)
    {
        if (lineageId == Guid.Empty)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_lineage", "轨迹 Id 不能为空。"));
        }

        if (_lineage is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "analysis.lineage_unavailable", "轨迹存储未接入，无法分析改包影响。"));
        }

        if (_engine is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "analysis.engine_unavailable", "包分析引擎未加载。"));
        }

        var lineage = await _lineage.GetAsync(lineageId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "analysis.lineage_not_found", $"未找到轨迹 {lineageId}。"));

        var verification = await _engine.VerifyModificationAsync(lineageId, lineage, _services ?? EmptyServices.Instance, ct).ConfigureAwait(false);
        if (verification.Insights is { Count: > 0 })
        {
            await _lineage.SaveInsightsAsync(lineage.SessionId, verification.Insights, ct).ConfigureAwait(false);
        }

        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Info,
            Category,
            LogEvents.AnalysisCompleted,
            $"改包影响分析完成：轨迹 {lineageId}，结论 {verification.Verdict}，洞察 {verification.Insights?.Count ?? 0} 条。"));
        return verification;
    }

    /// <summary>记录洞察反馈（采纳 / 拒绝 / 误报等）。洞察 Id 为空返回 <c>Validation</c>。</summary>
    /// <param name="insightId">洞察 Id。</param>
    /// <param name="sessionId">会话 Id（可空）。</param>
    /// <param name="feedback">反馈类型。</param>
    /// <param name="ct">取消令牌。</param>
    public Task RecordFeedbackAsync(string insightId, long? sessionId, AnalysisFeedback feedback, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(insightId))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "analysis.invalid_insight", "洞察 Id 不能为空。"));
        }

        return _feedback.RecordAsync(insightId.Trim(), sessionId, feedback, ct);
    }

    /// <summary>查询某洞察最近一次反馈（无记录返回 <c>null</c>）。</summary>
    /// <param name="insightId">洞察 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AnalysisFeedback?> GetFeedbackAsync(string insightId, CancellationToken ct = default) =>
        _feedback.GetAsync(insightId, ct);

    private AnalysisReport BuildEmptyReport(AnalysisRequest request, long elapsedMs, string warning)
    {
        return new AnalysisReport(
            Interlocked.Increment(ref _nextReportId),
            request.Scope.SessionId,
            request,
            [],
            [warning],
            AnalysisRunKind.OfflineFallback,
            new AnalysisStats(ElapsedMs: elapsedMs, Degraded: true),
            _clock.UtcNow);
    }

    private async Task PublishCompletedAsync(AnalysisReport report, long elapsedMs)
    {
        if (_bus is null)
        {
            return;
        }

        try
        {
            await _bus.PublishAsync(
                new AnalysisCompleted(
                    report.Id,
                    report.SessionId,
                    report.Request.Kind,
                    report.Insights.Count,
                    report.Stats.UsedLlm,
                    elapsedMs,
                    report.At),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Debug, Category, LogEvents.AnalysisCompleted, $"分析完成事件发布失败（已忽略）：{ex.Message}"));
        }
    }

    private void PutCache(ulong key, AnalysisReport report, DateTimeOffset expiresAt, AnalysisRequest request, long sessionPackets)
    {
        if (request.Kind == AnalysisKind.ModificationImpact)
        {
            return;
        }

        var entry = new CacheEntry(
            report,
            expiresAt,
            request.Scope.SessionId,
            sessionPackets,
            ReferencedPacketIds(request, report));

        var capacity = Math.Max(1, _options.CacheCapacity);
        lock (_cacheGate)
        {
            var now = _clock.UtcNow;
            if (_cache.Count >= capacity)
            {
                foreach (var stale in _cache.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList())
                {
                    _cache.Remove(stale);
                }

                while (_cache.Count >= capacity)
                {
                    var oldest = _cache.OrderBy(pair => pair.Value.ExpiresAt).First().Key;
                    _cache.Remove(oldest);
                }
            }

            _cache[key] = entry;
        }
    }

    /// <summary>按包 Id 精确失效（改包 / 重新解析后调用）：移除证据引用该包的缓存报告，返回移除条数。</summary>
    /// <param name="packetId">包 Id。</param>
    public int InvalidatePacket(long packetId)
    {
        lock (_cacheGate)
        {
            var keys = _cache.Where(pair => pair.Value.PacketIds.Contains(packetId)).Select(pair => pair.Key).ToList();
            foreach (var key in keys)
            {
                _cache.Remove(key);
            }

            return keys.Count;
        }
    }

    /// <summary>
    /// 缓存是否仍可信：未过期，且（会话范围）会话包数未变——包数变化即说明有新包追加，旧报告已不是当前快照。
    /// 未注入存储时只能按 TTL 失效。
    /// </summary>
    private async ValueTask<bool> IsCacheFreshAsync(CacheEntry entry, DateTimeOffset now, CancellationToken ct)
    {
        if (entry.ExpiresAt <= now)
        {
            return false;
        }

        if (entry.SessionId is { } sessionId && _store is not null)
        {
            return await _store.CountPacketsAsync(sessionId, ct).ConfigureAwait(false) == entry.SessionPacketCount;
        }

        return true;
    }

    /// <summary>会话当前包数（未注入存储或非会话范围时返回 0，此时缓存只看 TTL）。</summary>
    private async ValueTask<long> CountSessionPacketsAsync(long? sessionId, CancellationToken ct) =>
        sessionId is { } id && _store is not null
            ? await _store.CountPacketsAsync(id, ct).ConfigureAwait(false)
            : 0;

    /// <summary>报告涉及的包 Id 集合：请求显式范围 ∪ 洞察证据引用的包。</summary>
    private static HashSet<long> ReferencedPacketIds(AnalysisRequest request, AnalysisReport report)
    {
        var ids = new HashSet<long>();
        if (request.Scope.PacketIds is { } scoped)
        {
            ids.UnionWith(scoped);
        }

        foreach (var insight in report.Insights)
        {
            foreach (var evidence in insight.Evidence)
            {
                if (evidence.PacketId is { } packetId)
                {
                    ids.Add(packetId);
                }
            }
        }

        return ids;
    }

    /// <summary>缓存条目：报告 + 失效指纹（会话包数快照 + 证据引用包 Id）。</summary>
    private sealed record CacheEntry(
        AnalysisReport Report,
        DateTimeOffset ExpiresAt,
        long? SessionId,
        long SessionPacketCount,
        IReadOnlySet<long> PacketIds);

    private static bool IsEmptyScope(AnalysisScope scope)
    {
        if (scope.Kind is AnalysisScopeKind.Session or AnalysisScopeKind.TimeRange or AnalysisScopeKind.FilterResult)
        {
            return false;
        }

        return (scope.PacketIds?.Count ?? 0) == 0
            && (scope.ExchangeIds?.Count ?? 0) == 0
            && (scope.FlowIds?.Count ?? 0) == 0
            && scope.SessionId is null;
    }

    private static ulong ComputeKey(AnalysisRequest request)
    {
        var hash = new HashCode();
        hash.Add((int)request.Kind);
        hash.Add((int)request.Scope.Kind);
        hash.Add(request.Scope.SessionId);
        hash.Add(request.PlaybookId, StringComparer.Ordinal);
        hash.Add(request.OfflineOnly);
        hash.Add(request.IncludePayload);
        hash.Add(request.MaxInsights);
        hash.Add(request.FocusField, StringComparer.Ordinal);
        hash.Add(request.Scope.FilterExpression, StringComparer.Ordinal);
        hash.Add(request.Scope.From);
        hash.Add(request.Scope.To);
        AddIds(ref hash, request.Scope.PacketIds);
        AddIds(ref hash, request.Scope.ExchangeIds);
        AddIds(ref hash, request.Scope.FlowIds);
        return unchecked((ulong)(uint)hash.ToHashCode() << 32 | (uint)request.MaxInsights);
    }

    private static void AddIds(ref HashCode hash, IReadOnlyList<long>? ids)
    {
        if (ids is null)
        {
            hash.Add(-1);
            return;
        }

        hash.Add(ids.Count);
        foreach (var id in ids)
        {
            hash.Add(id);
        }
    }

    private sealed class EmptyServices : IServiceProvider
    {
        public static EmptyServices Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
