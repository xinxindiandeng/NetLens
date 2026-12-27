namespace NetLens.Services.Analysis;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Ai;
using NetLens.Services.Ai;

/// <summary>LLM 综合结果（F104）。</summary>
/// <param name="Insights">通过证据校验的洞察。</param>
/// <param name="DroppedByVerifier">因无有效证据 / 缺字段被丢弃的条数。</param>
/// <param name="ErrorCode">失败 / 降级码（可空，如 <c>AI-2001</c> / <c>analysis.llm_invalid_json</c>）。</param>
/// <param name="ModelId">模型标识（可空）。</param>
/// <param name="Downgraded">因部分证据编号无效 / 越界而降置信度的条数。</param>
public sealed record LlmSynthesisResult(
    IReadOnlyList<AnalysisInsight> Insights,
    int DroppedByVerifier,
    string? ErrorCode,
    string? ModelId,
    int Downgraded = 0);

/// <summary>
/// LLM 洞察综合（F104 §12.5）：把证据目录与离线结论组织成严格 JSON 提示词，经 <see cref="AiProviderSettingsService"/>
/// 调用当前生效 Provider（支持 SSE 增量），再把回答解析成洞察，并逐条按证据目录校验（防幻觉：无有效证据不采纳）。
/// 只做提示词与解析，不联网、不落库；失败如实返回降级码，由调用方回退离线结果。
/// </summary>
public sealed class LlmInsightSynthesizer
{
    private const int MaxEvidenceInPrompt = 40;
    private const int MaxOfflineInPrompt = 8;

    private readonly AiProviderSettingsService _settings;
    private readonly IClock _clock;

    /// <summary>构造综合器。</summary>
    /// <param name="settings">AI Provider 设置服务（自带脱敏 / 断路器 / 降级）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public LlmInsightSynthesizer(AiProviderSettingsService settings, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>一次性提问（非流式）。</summary>
    /// <param name="prompt">提示词。</param>
    /// <param name="maxTokens">输出上限。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiAnswer> AskAsync(string prompt, int maxTokens, CancellationToken ct) =>
        _settings.AskAsync(new AiQuestion(prompt, MaxTokens: Math.Max(256, maxTokens)), ct);

    /// <summary>流式提问（SSE 增量；Provider 不支持流式时退化为一次性分片）。</summary>
    /// <param name="prompt">提示词。</param>
    /// <param name="maxTokens">输出上限。</param>
    /// <param name="ct">取消令牌。</param>
    public IAsyncEnumerable<AiAnswerChunk> StreamAsync(string prompt, int maxTokens, CancellationToken ct) =>
        _settings.AskStreamingAsync(new AiQuestion(prompt, MaxTokens: Math.Max(256, maxTokens)), ct);

    /// <summary>组织严格 JSON 提示词：只给证据编号与摘要，不给载荷原文。</summary>
    /// <param name="request">分析请求。</param>
    /// <param name="packets">已装载的输入包。</param>
    /// <param name="catalog">证据目录。</param>
    /// <param name="offline">离线启发式结论。</param>
    public static string BuildPrompt(
        AnalysisRequest request,
        IReadOnlyList<PacketRecord> packets,
        EvidenceCatalog catalog,
        IReadOnlyList<AnalysisInsight> offline)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(packets);
        ArgumentNullException.ThrowIfNull(catalog);

        var playbook = AnalysisPlaybookCatalog.Resolve(request);
        var builder = new StringBuilder();
        builder.AppendLine("你是抓包分析助手。只依据下面的证据清单推理，禁止编造清单之外的证据编号或数据。");
        builder.AppendLine("输出必须是严格 JSON（不要 Markdown 代码块、不要任何解释文字），结构：");
        builder.AppendLine(
            "{\"insights\":[{\"kind\":\"General|Anomaly|RootCause|Security|Performance|ProtocolError|SessionSummary\","
            + "\"severity\":\"High|Medium|Low|Info\",\"title\":\"不超过 30 字\",\"summary\":\"不超过 120 字\","
            + "\"rootCause\":\"可空\",\"suggestedFix\":\"可空\",\"confidence\":0.6,\"evidenceIds\":[\"E1\"]}]}");
        builder.AppendLine($"约束：evidenceIds 只能取下列编号且至少 1 个；最多 {Limit(request, playbook)} 条洞察。");
        builder.AppendLine($"分析目标：{request.Kind}；范围：{request.Scope.Kind}；输入包 {packets.Count} 个；"
            + $"流 {packets.Where(packet => packet.FlowId is not null).Select(packet => packet.FlowId!.Value).Distinct().Count()} 条。");
        builder.AppendLine($"剧本：{playbook.DisplayName}（关注：{playbook.Focus}）");
        if (!string.IsNullOrWhiteSpace(request.FocusField))
        {
            builder.AppendLine($"聚焦字段：{request.FocusField}");
        }

        builder.AppendLine("证据清单：");
        foreach (var evidence in catalog.All.Take(MaxEvidenceInPrompt))
        {
            builder.AppendLine($"{evidence.Id} [{evidence.Kind}] {evidence.Summary}");
        }

        if (offline.Count > 0)
        {
            builder.AppendLine("离线启发式结论（可引用、可修正）：");
            foreach (var insight in offline.Take(MaxOfflineInPrompt))
            {
                builder.AppendLine($"- [{insight.Severity}] {insight.Title}：{insight.Summary}");
            }
        }

        return builder.ToString();
    }

    /// <summary>解析模型回答：取严格 JSON、逐条按证据目录校验，无有效证据的洞察丢弃并计数。</summary>
    /// <param name="text">模型原始输出（可含代码块包裹）。</param>
    /// <param name="request">分析请求（提供类型 / 条数兜底）。</param>
    /// <param name="catalog">证据目录（唯一合法证据来源）。</param>
    /// <param name="modelId">模型标识（可空）。</param>
    public LlmSynthesisResult Parse(string text, AnalysisRequest request, EvidenceCatalog catalog, string? modelId)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);

        var json = ExtractJsonObject(text);
        if (json is null)
        {
            return new LlmSynthesisResult([], 0, "analysis.llm_invalid_json", modelId);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return new LlmSynthesisResult([], 0, "analysis.llm_invalid_json", modelId);
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("insights", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return new LlmSynthesisResult([], 0, "analysis.llm_invalid_json", modelId);
            }

            var playbook = AnalysisPlaybookCatalog.Resolve(request);
            var limit = Limit(request, playbook);
            var insights = new List<AnalysisInsight>();
            var dropped = 0;
            var downgraded = 0;
            foreach (var item in items.EnumerateArray())
            {
                if (insights.Count >= limit)
                {
                    break;
                }

                var title = Text(item, "title");
                var summary = Text(item, "summary");
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(summary))
                {
                    dropped++;
                    continue;
                }

                var verification = InsightVerifier.Verify(EvidenceIds(item), Confidence(item), catalog, request.Scope);
                if (verification.Dropped)
                {
                    // 防幻觉：模型给不出目录内证据的结论一律不采纳。
                    dropped++;
                    continue;
                }

                if (verification.Downgraded)
                {
                    downgraded++;
                }

                var kind = KindOf(Text(item, "kind"), request.Kind);
                insights.Add(new AnalysisInsight(
                    InsightEngine.StableId(kind, title!.Trim()),
                    kind,
                    SeverityOf(Text(item, "severity")),
                    title!.Trim(),
                    summary!.Trim(),
                    Text(item, "rootCause")?.Trim(),
                    Text(item, "suggestedFix")?.Trim(),
                    verification.Evidence,
                    verification.Confidence,
                    ["LLM 综合", "已证据校验"],
                    playbook.Id,
                    AnalysisRunKind.Llm,
                    modelId,
                    _clock.UtcNow));
            }

            return new LlmSynthesisResult(insights, dropped, null, modelId, downgraded);
        }
    }

    /// <summary>条数上限：请求值与剧本上限取小（至少 1）。</summary>
    private static int Limit(AnalysisRequest request, AnalysisPlaybook playbook) =>
        Math.Max(1, Math.Min(request.MaxInsights, playbook.MaxInsights));

    private static string? ExtractJsonObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static IEnumerable<string> EvidenceIds(JsonElement item)
    {
        if (!item.TryGetProperty("evidenceIds", out var ids) || ids.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var element in ids.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > 0 } id)
            {
                yield return id;
            }
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static double Confidence(JsonElement item) =>
        item.TryGetProperty("confidence", out var element) && element.ValueKind == JsonValueKind.Number
            ? Math.Clamp(element.GetDouble(), 0d, 1d)
            : 0.5;

    private static AnalysisKind KindOf(string? text, AnalysisKind fallback) =>
        Enum.TryParse<AnalysisKind>(text, ignoreCase: true, out var kind) ? kind : fallback;

    private static InsightSeverity SeverityOf(string? text) =>
        Enum.TryParse<InsightSeverity>(text, ignoreCase: true, out var severity) ? severity : InsightSeverity.Medium;
}
