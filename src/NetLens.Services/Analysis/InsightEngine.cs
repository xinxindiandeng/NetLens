namespace NetLens.Services.Analysis;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Query;

/// <summary>离线启发式洞察引擎选项。</summary>
/// <param name="MaxInputs">默认输入包上限（范围内的 <see cref="AnalysisScope.MaxItems"/> 优先）。</param>
/// <param name="MinExpertSeverity">纳入结论的最低专家等级（默认 <see cref="ExpertSeverity.Note"/>）。</param>
/// <param name="MaxEvidence">单条洞察最多引用的证据条数。</param>
public sealed record InsightEngineOptions(
    int MaxInputs = 200,
    ExpertSeverity MinExpertSeverity = ExpertSeverity.Note,
    int MaxEvidence = 10);

/// <summary>
/// 包分析引擎（§3.5.4 / §12）：默认离线启发式——只读 <see cref="PacketRecord"/> 与专家信息做确定性归因，不联网、不改包；
/// 注入 <see cref="LlmInsightSynthesizer"/> 且请求未要求离线时，追加 LLM 严格 JSON 综合（F104），模型结论逐条按
/// <see cref="EvidenceCatalog"/> 校验（无有效证据不采纳）。洞察经证据目录登记后产出，同标题合并去重并按严重度 /
/// 置信度排序取前 N（F106）；报告级缓存与失效由 <see cref="PacketAnalysisService"/> 负责（F108）。
/// </summary>
public sealed class InsightEngine : IInsightEngine
{
    private readonly TrafficQueryService _query;
    private readonly InsightEngineOptions _options;
    private readonly IClock _clock;
    private readonly LlmInsightSynthesizer? _synthesizer;
    private readonly InsightFeedbackStore? _feedback;

    /// <summary>构造引擎。</summary>
    /// <param name="query">流量查询服务（只读读取包记录）。</param>
    /// <param name="options">选项（可空，用默认值）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    /// <param name="synthesizer">LLM 综合器（可空 = 纯离线，不调用模型）。</param>
    /// <param name="feedback">反馈存储（可空；有则按最近一次反馈调整置信度，F113 排序先验）。</param>
    public InsightEngine(
        TrafficQueryService query,
        InsightEngineOptions? options = null,
        IClock? clock = null,
        LlmInsightSynthesizer? synthesizer = null,
        InsightFeedbackStore? feedback = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
        _options = options ?? new InsightEngineOptions();
        _clock = clock ?? SystemClock.Instance;
        _synthesizer = synthesizer;
        _feedback = feedback;
    }

    /// <inheritdoc />
    public async ValueTask<AnalysisReport> AnalyzeAsync(
        AnalysisRequest request,
        IProgress<AnalysisProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var warnings = new List<string>();

        progress?.Report(new AnalysisProgress("Loading", 10));
        var packets = await LoadAsync(request, warnings, ct).ConfigureAwait(false);

        progress?.Report(new AnalysisProgress("Analyzing", 50));
        var catalog = new EvidenceCatalog();
        var insights = new List<AnalysisInsight>();
        var playbook = AnalysisPlaybookCatalog.Resolve(request);
        insights.AddRange(BuildExpertInsights(packets, request, catalog, playbook));
        if (playbook.IncludeOverview && BuildOverview(packets, catalog) is { } overview)
        {
            insights.Add(overview);
        }

        var offlineCount = insights.Count;
        var llmInsights = new List<AnalysisInsight>();
        var dropped = 0;
        var usedLlm = false;
        var promptTokens = 0;
        var completionTokens = 0;
        var requestedLlm = ShouldSynthesize(request, playbook) && catalog.Count > 0;
        if (requestedLlm)
        {
            progress?.Report(new AnalysisProgress("Synthesizing", 70));
            var prompt = LlmInsightSynthesizer.BuildPrompt(request, packets, catalog, insights);
            var answer = await _synthesizer!.AskAsync(prompt, Budget(request, playbook), ct).ConfigureAwait(false);
            usedLlm = answer.FromAi;
            promptTokens = answer.PromptTokens;
            completionTokens = answer.CompletionTokens;
            if (usedLlm)
            {
                var parsed = _synthesizer.Parse(answer.Text, request, catalog, answer.Model);
                llmInsights.AddRange(parsed.Insights);
                dropped = parsed.DroppedByVerifier;
                if (parsed.Downgraded > 0)
                {
                    warnings.Add($"analysis.evidence_partial：{parsed.Downgraded} 条洞察引用了无效 / 越界证据，已降置信度。");
                }
                if (parsed.ErrorCode is { } parseError)
                {
                    warnings.Add($"analysis.llm_unavailable：{parseError}，已保留离线启发式结论。");
                }
            }
            else
            {
                warnings.Add($"analysis.llm_unavailable：{answer.ErrorCode ?? "AI-2001"}，已回退离线启发式结论。");
            }
        }

        insights.AddRange(llmInsights);
        var ranked = Rank(await ApplyPriorAsync(insights, ct).ConfigureAwait(false)).Select(insight => insight with { PlaybookId = playbook.Id }).ToList();
        var limit = Limit(request, playbook);
        var capped = ranked.Take(limit).ToList();
        if (capped.Count < ranked.Count)
        {
            warnings.Add($"analysis.truncated：产出 {ranked.Count} 条洞察，按严重度保留前 {capped.Count} 条。");
        }

        if (packets.Count == 0 && warnings.Count == 0)
        {
            warnings.Add("analysis.no_input：范围内没有可分析的包。");
        }

        progress?.Report(new AnalysisProgress("Done", 100, capped.Count));
        var stats = new AnalysisStats(
            InputPackets: packets.Count,
            InputFlows: packets.Where(packet => packet.FlowId is not null).Select(packet => packet.FlowId!.Value).Distinct().Count(),
            AnalyzerInsights: offlineCount,
            LlmInsights: llmInsights.Count,
            DroppedByVerifier: dropped,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens,
            UsedLlm: usedLlm,
            Degraded: requestedLlm && !usedLlm);
        return new AnalysisReport(
            0,
            request.Scope.SessionId,
            request,
            capped,
            warnings,
            usedLlm ? AnalysisRunKind.Hybrid : AnalysisRunKind.Heuristic,
            stats,
            _clock.UtcNow);
    }

    /// <summary>
    /// 流式分析：进度 → （可选）LLM <c>SynthesisDelta</c> 增量 → 洞察（离线 <c>AnalyzerInsight</c> / 模型 <c>Insight</c>）
    /// → 警告 → <c>Done</c>。模型不可用时仍下发完整离线结论并带降级警告。
    /// </summary>
    /// <param name="request">分析请求。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<AnalysisStreamEvent> AnalyzeStreamingAsync(
        AnalysisRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var warnings = new List<string>();
        yield return new AnalysisStreamEvent(AnalysisStreamEventKind.Progress, Progress: new AnalysisProgress("Loading", 10));
        var packets = await LoadAsync(request, warnings, ct).ConfigureAwait(false);

        yield return new AnalysisStreamEvent(AnalysisStreamEventKind.Progress, Progress: new AnalysisProgress("Analyzing", 40));
        var catalog = new EvidenceCatalog();
        var playbook = AnalysisPlaybookCatalog.Resolve(request);
        var offline = new List<AnalysisInsight>(BuildExpertInsights(packets, request, catalog, playbook));
        if (playbook.IncludeOverview && BuildOverview(packets, catalog) is { } overview)
        {
            offline.Add(overview);
        }

        var llm = new List<AnalysisInsight>();
        if (ShouldSynthesize(request, playbook) && catalog.Count > 0)
        {
            yield return new AnalysisStreamEvent(AnalysisStreamEventKind.Progress, Progress: new AnalysisProgress("Synthesizing", 70));
            var prompt = LlmInsightSynthesizer.BuildPrompt(request, packets, catalog, offline);
            var buffer = new System.Text.StringBuilder();
            string? errorCode = null;
            string? modelId = null;
            await foreach (var chunk in _synthesizer!.StreamAsync(prompt, Budget(request, playbook), ct).ConfigureAwait(false))
            {
                modelId ??= chunk.Model;
                if (!string.IsNullOrEmpty(chunk.Text))
                {
                    buffer.Append(chunk.Text);
                    yield return new AnalysisStreamEvent(AnalysisStreamEventKind.SynthesisDelta, Text: chunk.Text);
                }

                if (chunk.ErrorCode is { } code)
                {
                    errorCode = code;
                }
            }

            if (errorCode is not null)
            {
                warnings.Add($"analysis.llm_unavailable：{errorCode}，已回退离线启发式结论。");
            }
            else
            {
                var parsed = _synthesizer.Parse(buffer.ToString(), request, catalog, modelId);
                llm.AddRange(parsed.Insights);
                if (parsed.Downgraded > 0)
                {
                    warnings.Add($"analysis.evidence_partial：{parsed.Downgraded} 条洞察引用了无效 / 越界证据，已降置信度。");
                }

                if (parsed.ErrorCode is { } parseError)
                {
                    warnings.Add($"analysis.llm_unavailable：{parseError}，已保留离线启发式结论。");
                }
            }
        }

        var limit = Limit(request, playbook);
        var emitted = 0;
        foreach (var insight in Rank(await ApplyPriorAsync([.. offline, .. llm], ct).ConfigureAwait(false)).Select(item => item with { PlaybookId = playbook.Id }).Take(limit))
        {
            ct.ThrowIfCancellationRequested();
            emitted++;
            yield return new AnalysisStreamEvent(
                insight.Engine == AnalysisRunKind.Llm ? AnalysisStreamEventKind.Insight : AnalysisStreamEventKind.AnalyzerInsight,
                Insight: insight);
        }

        foreach (var warning in warnings)
        {
            yield return new AnalysisStreamEvent(AnalysisStreamEventKind.Warning, Warning: warning);
        }

        yield return new AnalysisStreamEvent(
            AnalysisStreamEventKind.Done,
            Progress: new AnalysisProgress("Done", 100, emitted));
    }

    /// <summary>是否追加 LLM 综合：注入了综合器、请求未要求离线、剧本允许、且不是字段解释（字段解释走独立分支）。</summary>
    private bool ShouldSynthesize(AnalysisRequest request, AnalysisPlaybook playbook) =>
        _synthesizer is not null
        && playbook.AllowLlm
        && !request.OfflineOnly
        && request.Run?.OfflineOnly != true
        && request.Kind != AnalysisKind.FieldExplain;

    /// <summary>洞察上限：请求值与剧本上限取小（至少 1）。</summary>
    private static int Limit(AnalysisRequest request, AnalysisPlaybook playbook) =>
        Math.Max(1, Math.Min(request.MaxInsights, playbook.MaxInsights));

    /// <summary>输出预算（每条洞察约 160 token，至少 256）。</summary>
    private static int Budget(AnalysisRequest request, AnalysisPlaybook playbook) => Limit(request, playbook) * 160;

    /// <summary>解释某包某字段：基于包记录事实与相关专家提示给出离线解释（不重放协议树取字段值）。</summary>
    /// <param name="packetId">包 Id。</param>
    /// <param name="filterName">字段过滤名。</param>
    /// <param name="options">运行选项（离线引擎忽略远程 Provider 设置）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AnalysisInsight> ExplainFieldAsync(
        long packetId,
        string filterName,
        AiRunOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var packet = await _query.GetPacketAsync(packetId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "analysis.packet_not_found", $"未找到包 {packetId}。"));

        var catalog = new EvidenceCatalog();
        var evidence = new List<EvidenceRef>();
        evidence.Add(new EvidenceRef(
            catalog.Add(new EvidenceRef("", EvidenceKind.Packet, PacketId: packet.Id, FlowId: packet.FlowId, FilterName: filterName, Summary: $"{packet.TopProtocol} 包 #{packet.Id}")),
            EvidenceKind.Packet,
            packet.Id,
            packet.FlowId,
            Summary: $"{packet.TopProtocol} 包 #{packet.Id}"));

        var related = packet.Experts
            .Where(expert => Matches(expert, filterName))
            .OrderByDescending(expert => expert.Severity)
            .Take(_options.MaxEvidence)
            .ToList();
        foreach (var expert in related)
        {
            evidence.Add(new EvidenceRef(
                catalog.Add(new EvidenceRef("", EvidenceKind.Expert, PacketId: packet.Id, FlowId: packet.FlowId, FilterName: filterName, Summary: $"{expert.Dissector}：{expert.Summary}")),
                EvidenceKind.Expert,
                packet.Id,
                packet.FlowId,
                Summary: $"{expert.Dissector}：{expert.Summary}"));
        }

        var facts = $"包 #{packet.Id}（{packet.TopProtocol}/{packet.AppProtocol}，{packet.OriginalLength} 字节，"
            + $"{packet.Direction}，{packet.Timestamp:yyyy-MM-dd HH:mm:ss.fff}）";
        var summary = related.Count == 0
            ? $"{facts} 未记录与 {filterName} 相关的专家提示；离线引擎不重放协议树，字段值请在详情面板核对。"
            : $"{facts} 命中 {related.Count} 条相关专家提示：{string.Join("；", related.Select(expert => expert.Summary))}";
        var severity = related.Count == 0
            ? InsightSeverity.Info
            : related.Max(expert => ToSeverity(expert.Severity));

        return new AnalysisInsight(
            StableId(AnalysisKind.FieldExplain, $"字段解释：{filterName}"),
            AnalysisKind.FieldExplain,
            severity,
            $"字段解释：{filterName}",
            summary,
            related.FirstOrDefault()?.Detail,
            related.FirstOrDefault()?.SuggestedFilter,
            evidence,
            related.Count == 0 ? 0.3 : 0.7,
            ["字段解释", "离线启发式"],
            null,
            AnalysisRunKind.Heuristic,
            null,
            _clock.UtcNow);
    }

    /// <summary>改包影响验证：按轨迹节点与回抓边置信度给出判定，并产出对应洞察（不改写轨迹）。</summary>
    /// <param name="lineageId">轨迹 Id。</param>
    /// <param name="lineage">轨迹快照。</param>
    /// <param name="services">宿主服务（离线引擎不使用）。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<RecaptureVerification> VerifyModificationAsync(
        Guid lineageId,
        TrafficLineage lineage,
        IServiceProvider services,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lineage);
        ct.ThrowIfCancellationRequested();

        var catalog = new EvidenceCatalog();
        var failed = lineage.Nodes.Any(node => node.Kind == LineageNodeKind.Failed);
        var confidence = lineage.Links.Count == 0 ? 0 : lineage.Links.Max(link => link.Confidence);
        var verdict = failed ? RecaptureVerdict.RejectedByPeer
            : lineage.Links.Count == 0 ? RecaptureVerdict.NoResponse
            : confidence >= 0.8 ? RecaptureVerdict.AppliedAsIntended
            : confidence >= 0.4 ? RecaptureVerdict.PartiallyApplied
            : RecaptureVerdict.Unrelated;

        var evidence = new List<EvidenceRef>();
        foreach (var modification in lineage.Modifications.Take(_options.MaxEvidence))
        {
            var text = $"改包 {modification.RuleName}：{modification.Summary}";
            var id = catalog.Add(new EvidenceRef("", EvidenceKind.Modification, PacketId: modification.ResultPacketId, LineageId: lineageId, Summary: text));
            evidence.Add(new EvidenceRef(id, EvidenceKind.Modification, modification.ResultPacketId, LineageId: lineageId, Summary: text));
        }

        foreach (var link in lineage.Links.Take(_options.MaxEvidence))
        {
            var text = $"回抓置信度 {link.Confidence:P0}{(link.IsVerified ? "（已核验）" : string.Empty)}";
            var id = catalog.Add(new EvidenceRef("", EvidenceKind.Recapture, PacketId: link.OriginPacketId, LineageId: lineageId, Summary: text));
            evidence.Add(new EvidenceRef(id, EvidenceKind.Recapture, link.OriginPacketId, LineageId: lineageId, Summary: text));
        }

        var (severity, title, fix) = verdict switch
        {
            RecaptureVerdict.AppliedAsIntended => (InsightSeverity.Info, "改包按预期生效", (string?)null),
            RecaptureVerdict.PartiallyApplied => (InsightSeverity.Medium, "改包部分生效", "对比回抓与预期字段差异，确认对端是否按部分字段解析。"),
            RecaptureVerdict.RejectedByPeer => (InsightSeverity.High, "回抓被对端拒绝", "检查改包后字段合法性（长度、校验、协议约束）与对端错误响应。"),
            RecaptureVerdict.Unrelated => (InsightSeverity.Low, "回抓结果与改包无关", "确认回抓关联信号（流/事务/时序）是否匹配本次改包。"),
            _ => (InsightSeverity.Medium, "改包未见回抓", "确认抓包点覆盖对端响应，或延长回抓等待窗口后重试。"),
        };

        var summary = $"轨迹 {lineage.Title}：改包 {lineage.Modifications.Count} 条，回抓边 {lineage.Links.Count} 条，"
            + $"最高置信度 {confidence:P0}，判定 {verdict}。";
        var insight = new AnalysisInsight(
            StableId(AnalysisKind.ModificationImpact, title),
            AnalysisKind.ModificationImpact,
            severity,
            title,
            summary,
            null,
            fix,
            evidence,
            0.6,
            ["改包影响", "离线启发式"],
            null,
            AnalysisRunKind.Heuristic,
            null,
            _clock.UtcNow);

        return ValueTask.FromResult(new RecaptureVerification(
            lineageId,
            verdict,
            confidence,
            [],
            [.. evidence.Select(item => item.Id)],
            summary,
            _clock.UtcNow,
            [insight]));
    }

    private async Task<List<PacketRecord>> LoadAsync(AnalysisRequest request, List<string> warnings, CancellationToken ct)
    {
        var scope = request.Scope;
        var max = Math.Clamp(scope.MaxItems > 0 ? scope.MaxItems : _options.MaxInputs, 1, PacketQuery.MaxLimit);
        var packets = new List<PacketRecord>();

        void Truncate() => warnings.Add($"analysis.input_truncated：输入包超过上限 {max}，仅分析前 {max} 个。");

        switch (scope.Kind)
        {
            case AnalysisScopeKind.Packet:
            case AnalysisScopeKind.SelectedPackets:
                foreach (var id in scope.PacketIds ?? [])
                {
                    if (packets.Count >= max)
                    {
                        Truncate();
                        break;
                    }

                    if (await _query.GetPacketAsync(id, ct).ConfigureAwait(false) is { } record)
                    {
                        packets.Add(record);
                    }
                }

                break;

            case AnalysisScopeKind.Flow:
            case AnalysisScopeKind.FlowSet:
                if (scope.SessionId is not { } flowSession)
                {
                    warnings.Add("analysis.scope_needs_session：按流分析需要会话 Id。");
                    break;
                }

                foreach (var flowId in scope.FlowIds ?? [])
                {
                    await foreach (var record in _query.QueryPacketsAsync(new PacketQuery(flowSession, null, max, FlowId: flowId), ct).ConfigureAwait(false))
                    {
                        if (packets.Count >= max)
                        {
                            break;
                        }

                        packets.Add(record);
                    }

                    if (packets.Count >= max)
                    {
                        Truncate();
                        break;
                    }
                }

                break;

            case AnalysisScopeKind.Session:
            case AnalysisScopeKind.TimeRange:
                if (scope.SessionId is not { } sessionId)
                {
                    warnings.Add("analysis.scope_needs_session：分析需要会话 Id。");
                    break;
                }

                await foreach (var record in _query.EnumerateSessionAsync(sessionId, ct).ConfigureAwait(false))
                {
                    if (scope.Kind == AnalysisScopeKind.TimeRange
                        && ((scope.From is { } from && record.Timestamp < from) || (scope.To is { } to && record.Timestamp > to)))
                    {
                        continue;
                    }

                    if (packets.Count >= max)
                    {
                        Truncate();
                        break;
                    }

                    packets.Add(record);
                }

                break;

            default:
                // ponytail: 过滤结果/HTTP 事务范围需要过滤器重放与事务拼装，暂不接入；升级点是接 FilterSearchService / ExchangeReader。
                warnings.Add($"analysis.scope_unsupported：离线启发式引擎暂不支持 {scope.Kind} 范围，请改用会话或包范围。");
                break;
        }

        return packets;
    }

    private List<AnalysisInsight> BuildExpertInsights(
        List<PacketRecord> packets,
        AnalysisRequest request,
        EvidenceCatalog catalog,
        AnalysisPlaybook playbook)
    {
        var groups = new Dictionary<(string Dissector, string Summary), (ExpertInfo Sample, List<PacketRecord> Packets)>();
        foreach (var packet in packets)
        {
            foreach (var expert in packet.Experts)
            {
                if (expert.Severity < _options.MinExpertSeverity)
                {
                    continue;
                }

                var key = (expert.Dissector ?? string.Empty, expert.Summary);
                if (groups.TryGetValue(key, out var found))
                {
                    found.Packets.Add(packet);
                }
                else
                {
                    groups[key] = (expert, [packet]);
                }
            }
        }

        var insights = new List<AnalysisInsight>();
        foreach (var (sample, hits) in groups.Values)
        {
            var kind = ClassifyKind(sample, request);
            if (playbook.Kinds.Count > 0 && !playbook.Kinds.Contains(kind))
            {
                // 剧本路由：不相关类型的专家结论不进入本剧本的报告（证据也不登记，避免污染提示词清单）。
                continue;
            }

            var severity = ToSeverity(sample.Severity);
            var evidence = new List<EvidenceRef>();
            foreach (var packet in hits.Take(_options.MaxEvidence))
            {
                var id = catalog.Add(new EvidenceRef(
                    "",
                    EvidenceKind.Expert,
                    PacketId: packet.Id,
                    FlowId: packet.FlowId,
                    FilterName: sample.SuggestedFilter,
                    Offset: sample.Offset,
                    Length: sample.Length,
                    Summary: $"{sample.Dissector}：{sample.Summary}"));
                evidence.Add(new EvidenceRef(id, EvidenceKind.Expert, packet.Id, packet.FlowId, FilterName: sample.SuggestedFilter, Summary: sample.Summary));
            }

            var summary = hits.Count == 1
                ? $"包 #{hits[0].Id}：{sample.Detail ?? sample.Summary}"
                : $"共 {hits.Count} 个包命中（首个包 #{hits[0].Id}）：{sample.Detail ?? sample.Summary}";
            insights.Add(new AnalysisInsight(
                StableId(kind, sample.Summary),
                kind,
                severity,
                sample.Summary,
                summary,
                sample.Detail,
                sample.SuggestedFilter is null ? null : $"在显示过滤器中执行 {sample.SuggestedFilter} 复现",
                evidence,
                ConfidenceFor(sample.Severity),
                ["专家提示", "离线启发式"],
                null,
                AnalysisRunKind.Heuristic,
                null,
                _clock.UtcNow));
        }

        return insights;
    }

    private AnalysisInsight? BuildOverview(List<PacketRecord> packets, EvidenceCatalog catalog)
    {
        if (packets.Count == 0)
        {
            return null;
        }

        var bytes = packets.Sum(packet => (long)packet.OriginalLength);
        var flows = packets.Where(packet => packet.FlowId is not null).Select(packet => packet.FlowId!.Value).Distinct().Count();
        var protocols = string.Join("、", packets
            .GroupBy(packet => packet.AppProtocol)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.ToString(), StringComparer.Ordinal)
            .Take(3)
            .Select(group => $"{group.Key}×{group.Count()}"));
        var evidence = new List<EvidenceRef>();
        foreach (var packet in packets.Take(3))
        {
            var id = catalog.Add(new EvidenceRef("", EvidenceKind.Packet, PacketId: packet.Id, FlowId: packet.FlowId, Summary: $"{packet.TopProtocol} 包 #{packet.Id}"));
            evidence.Add(new EvidenceRef(id, EvidenceKind.Packet, packet.Id, packet.FlowId, Summary: $"{packet.TopProtocol} 包 #{packet.Id}"));
        }

        return new AnalysisInsight(
            StableId(AnalysisKind.General, $"范围概览：{packets.Count} 包 / {bytes} 字节"),
            AnalysisKind.General,
            InsightSeverity.Info,
            $"范围概览：{packets.Count} 包 / {bytes} 字节",
            $"协议分布 {protocols}；涉及 {flows} 条流；时间 {packets.Min(packet => packet.Timestamp):HH:mm:ss}–{packets.Max(packet => packet.Timestamp):HH:mm:ss}。",
            null,
            null,
            evidence,
            0.9,
            ["概览", "离线启发式"],
            null,
            AnalysisRunKind.Heuristic,
            null,
            _clock.UtcNow);
    }

    /// <summary>
    /// 稳定洞察 Id（`an-` + `Kind|Title` 的 SHA-256 前 16 位）：同一结论跨多次分析得到同一 Id，
    /// 反馈才能命中（F113）；标题带包号 / 计数的概览类洞察会随范围变化而换 Id。
    /// LLM 综合器产出的洞察也走这里。
    /// </summary>
    internal static string StableId(AnalysisKind kind, string title) =>
        "an-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{kind}|{title}")))[..16].ToLowerInvariant();

    /// <summary>按最近一次反馈调置信度（F113 排序先验）：采纳 +0.1（上限 1），拒绝 / 忽略 ×0.5，无反馈原样。</summary>
    private async Task<List<AnalysisInsight>> ApplyPriorAsync(IReadOnlyList<AnalysisInsight> insights, CancellationToken ct)
    {
        if (_feedback is null)
        {
            return [.. insights];
        }

        var adjusted = new List<AnalysisInsight>(insights.Count);
        foreach (var insight in insights)
        {
            var feedback = await _feedback.GetAsync(insight.Id, ct).ConfigureAwait(false);
            adjusted.Add(feedback switch
            {
                AnalysisFeedback.Accepted => insight with { Confidence = Math.Min(1, insight.Confidence + 0.1) },
                AnalysisFeedback.Rejected or AnalysisFeedback.Dismissed => insight with { Confidence = insight.Confidence * 0.5 },
                _ => insight,
            });
        }

        return adjusted;
    }

    /// <summary>合并同类型同标题的洞察（证据去重），按严重度、置信度降序排序（F106）。</summary>
    private static List<AnalysisInsight> Rank(List<AnalysisInsight> insights) =>
    [
        .. insights
            .GroupBy(insight => (insight.Kind, insight.Title))
            .Select(group => group.Count() == 1 ? group.First() : group.First() with
            {
                Summary = $"{group.First().Summary}（合并 {group.Count()} 条同标题洞察）",
                Evidence = [.. group.SelectMany(insight => insight.Evidence).DistinctBy(item => item.Id)],
                Confidence = group.Max(insight => insight.Confidence),
            })
            .OrderByDescending(insight => (int)insight.Severity)
            .ThenByDescending(insight => insight.Confidence)
            .ThenBy(insight => insight.Title, StringComparer.Ordinal),
    ];

    private static bool Matches(ExpertInfo expert, string filterName) =>
        (expert.SuggestedFilter?.Contains(filterName, StringComparison.OrdinalIgnoreCase) ?? false)
        || expert.Id.Contains(filterName, StringComparison.OrdinalIgnoreCase)
        || expert.Dissector.Contains(filterName, StringComparison.OrdinalIgnoreCase);

    private static AnalysisKind ClassifyKind(ExpertInfo expert, AnalysisRequest request)
    {
        if (request.Kind is not (AnalysisKind.General or AnalysisKind.SessionSummary or AnalysisKind.Anomaly))
        {
            return request.Kind;
        }

        var text = $"{expert.Id} {expert.Summary}";
        if (Contains(text, "retrans", "重传", "乱序", "out-of-order", "rtt", "window", "零窗口"))
        {
            return AnalysisKind.Performance;
        }

        if (Contains(text, "malformed", "解析失败", "checksum", "校验", "5xx", "500", "502", "503"))
        {
            return AnalysisKind.ProtocolError;
        }

        return expert.Severity >= ExpertSeverity.Warn ? AnalysisKind.Anomaly : AnalysisKind.General;
    }

    private static bool Contains(string text, params string[] needles) =>
        needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));

    private static InsightSeverity ToSeverity(ExpertSeverity severity) => severity switch
    {
        ExpertSeverity.Error => InsightSeverity.High,
        ExpertSeverity.Warn => InsightSeverity.Medium,
        ExpertSeverity.Note => InsightSeverity.Low,
        _ => InsightSeverity.Info,
    };

    private static double ConfidenceFor(ExpertSeverity severity) => severity switch
    {
        ExpertSeverity.Error => 0.9,
        ExpertSeverity.Warn => 0.8,
        ExpertSeverity.Note => 0.6,
        _ => 0.4,
    };
}
