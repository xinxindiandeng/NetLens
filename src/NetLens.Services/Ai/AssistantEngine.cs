namespace NetLens.Services.Ai;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>助手诊断结果：离线启发式结论始终可用，模型回答只是补充（降级时带 <c>AI-2001</c>）。</summary>
/// <param name="Heuristic">离线启发式诊断（确定性，不依赖模型）。</param>
/// <param name="Answer">模型回答或离线回退文本。</param>
public sealed record AssistantDiagnosis(FlowDiagnosis Heuristic, AiAnswer Answer)
{
    /// <summary>回答是否来自模型。</summary>
    public bool FromAi => Answer.FromAi;

    /// <summary>降级/失败码（可空，通常 <c>AI-2001</c>）。</summary>
    public string? ErrorCode => Answer.ErrorCode;
}

/// <summary>自然语言到显示过滤器的建议：确定性映射始终可用，模型结果可用时优先采用。</summary>
/// <param name="Filter">建议的显示过滤器表达式。</param>
/// <param name="FromAi">表达式是否由模型给出。</param>
/// <param name="ErrorCode">降级/失败码（可空）。</param>
/// <param name="Rationale">命中关键词 / 采用依据（中文）。</param>
public sealed record FilterSuggestion(string Filter, bool FromAi, string? ErrorCode = null, string? Rationale = null);

/// <summary>
/// AI 助手引擎（M13 §4.13）：统一承接「问 / 解释包 / 诊断流 / 总结 / 生成过滤建议」。
/// 只做提示词组织与脱敏，不直接联网；远程调用一律经 <see cref="IAiEngine"/>（通常是带断路器的路由器或 Provider 设置服务），
/// 失败或未配置时保留确定性结论并如实标注 <c>AI-2001</c>，不伪造模型输出。
/// </summary>
public sealed class AssistantEngine
{
    private const int MaxContextChars = 4000;

    private readonly IAiEngine _engine;
    private readonly HeuristicDiagnosisEngine _heuristics;

    /// <summary>构造助手引擎（注入引擎实现，便于测试与离线回退）。</summary>
    /// <param name="engine">AI 引擎（远程 Provider、路由器或离线回退）。</param>
    /// <param name="heuristics">离线启发式诊断引擎（可空，用缺省阈值）。</param>
    public AssistantEngine(IAiEngine engine, HeuristicDiagnosisEngine? heuristics = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _heuristics = heuristics ?? new HeuristicDiagnosisEngine();
    }

    /// <summary>构造助手引擎（走 Provider 设置服务：自动脱敏、断路器与降级日志）。</summary>
    /// <param name="settings">AI Provider 设置服务。</param>
    /// <param name="heuristics">离线启发式诊断引擎（可空，用缺省阈值）。</param>
    public AssistantEngine(AiProviderSettingsService settings, HeuristicDiagnosisEngine? heuristics = null)
        : this(new SettingsAiEngine(settings), heuristics)
    {
    }

    /// <summary>当前离线启发式引擎。</summary>
    public HeuristicDiagnosisEngine Heuristics => _heuristics;

    /// <summary>自由提问（先脱敏，再交给引擎）；未配置 / 失败时由引擎降级并标 <c>AI-2001</c>。</summary>
    /// <param name="prompt">用户问题。</param>
    /// <param name="contextRefs">上下文引用（如 <c>flow:12</c>、<c>packet:34</c>）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiAnswer> AskAsync(string prompt, IReadOnlyList<string>? contextRefs = null, CancellationToken ct = default)
    {
        var redacted = PromptRedactor.Redact(prompt);
        return _engine.AskAsync(new AiQuestion(redacted, contextRefs), ct);
    }

    /// <summary>解释单个数据包：把协议、长度、方向、判定与专家提示组织成脱敏提示词。</summary>
    /// <param name="packet">包记录。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiAnswer> ExplainPacketAsync(PacketRecord packet, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packet);
        var builder = new StringBuilder();
        builder.Append("请解释这个数据包：协议、方向、长度、判定与专家提示各说明含义，不要编造未提供的信息。\n");
        builder.Append($"包 #{packet.Id}：会话 {packet.SessionId}，序号 {packet.Sequence}，方向 {packet.Direction}；\n");
        builder.Append($"协议：顶层 {packet.TopProtocol}，应用层 {packet.AppProtocol}；判定 {packet.Verdict}；\n");
        builder.Append($"长度：捕获 {packet.CapturedLength} 字节 / 原始 {packet.OriginalLength} 字节；\n");
        if (packet.FlowId is { } flowId)
        {
            builder.Append($"所属流：{flowId}；\n");
        }

        if (packet.Experts.Count > 0)
        {
            builder.Append("专家提示：\n");
            foreach (var expert in packet.Experts)
            {
                builder.Append($"- [{expert.Severity}] {expert.Summary}");
                if (!string.IsNullOrWhiteSpace(expert.Detail))
                {
                    builder.Append($"（{expert.Detail}）");
                }

                builder.Append('\n');
            }
        }
        else
        {
            builder.Append("专家提示：无。\n");
        }

        var prompt = PromptRedactor.Redact(Truncate(builder.ToString(), MaxContextChars));
        return _engine.AskAsync(new AiQuestion(prompt, [$"packet:{packet.Id}"]), ct);
    }

    /// <summary>
    /// 诊断一条流：先算离线启发式结论，再把指标与发现交给引擎补充解释。
    /// 模型不可用时仍返回完整启发式结论，回答带 <c>AI-2001</c>。
    /// </summary>
    /// <param name="flow">流快照。</param>
    /// <param name="experts">该流的专家信息（可空）。</param>
    /// <param name="exchanges">该流的 HTTP 事务（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AssistantDiagnosis> DiagnoseAsync(
        FlowSnapshot flow,
        IReadOnlyList<ExpertInfo>? experts = null,
        IReadOnlyList<Exchange>? exchanges = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var heuristic = _heuristics.Diagnose(flow, experts, exchanges);

        var builder = new StringBuilder();
        builder.Append("请基于以下抓包诊断材料，给出简明的原因分析与排查建议，不要编造未提供的数据。\n");
        builder.Append($"流 {flow.Id}：应用层 {flow.Application}，状态 {flow.State}，包 {flow.Packets}，上行 {flow.BytesUp} / 下行 {flow.BytesDown} 字节；\n");
        builder.Append($"指标：重传 {flow.Metrics.Retransmissions}，RTT {(flow.Metrics.RttMs is { } rtt ? $"{rtt:F0} ms" : "未知")}，RST {flow.Metrics.Resets}；\n");
        builder.Append($"离线结论：{heuristic.Summary}\n");
        if (heuristic.Findings.Count > 0)
        {
            builder.Append("离线发现：\n");
            foreach (var finding in heuristic.Findings)
            {
                builder.Append($"- [{finding.Severity}] {finding.Summary}");
                if (!string.IsNullOrWhiteSpace(finding.Evidence))
                {
                    builder.Append($"（证据：{finding.Evidence}）");
                }

                if (!string.IsNullOrWhiteSpace(finding.SuggestedFilter))
                {
                    builder.Append($" 建议过滤：{finding.SuggestedFilter}");
                }

                builder.Append('\n');
            }
        }

        var prompt = PromptRedactor.Redact(Truncate(builder.ToString(), MaxContextChars));
        var answer = await _engine.AskAsync(new AiQuestion(prompt, [$"flow:{flow.Id}"]), ct).ConfigureAwait(false);
        if (!answer.FromAi && answer.ErrorCode is null)
        {
            answer = answer with { ErrorCode = LogEvents.AiProviderDegraded };
        }

        return new AssistantDiagnosis(heuristic, answer);
    }

    /// <summary>总结一段抓包内容（会话 / 流 / 事务），超长材料会截断后再脱敏。</summary>
    /// <param name="scopeLabel">范围标签（如「会话 3」「流 12」）。</param>
    /// <param name="content">待总结文本。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiAnswer> SummarizeAsync(string scopeLabel, string content, CancellationToken ct = default)
    {
        var label = string.IsNullOrWhiteSpace(scopeLabel) ? "当前范围" : scopeLabel.Trim();
        var builder = new StringBuilder();
        builder.Append($"请用 3–5 条要点总结{label}的抓包内容，只依据以下材料，不要编造：\n");
        builder.Append(Truncate((content ?? string.Empty).Trim(), MaxContextChars));
        var prompt = PromptRedactor.Redact(builder.ToString());
        return _engine.AskAsync(new AiQuestion(prompt), ct);
    }

    /// <summary>
    /// 把自然语言描述转换为显示过滤器建议：先给出确定性关键词映射（始终可用），
    /// 再请引擎生成；模型给出有效表达式时优先采用，否则保留确定性结果并带 <c>AI-2001</c>。
    /// </summary>
    /// <param name="naturalLanguage">自然语言筛选需求。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<FilterSuggestion> GenerateFilterAsync(string naturalLanguage, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(naturalLanguage))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_prompt", "自然语言描述不能为空。"));
        }

        var deterministic = SuggestFilter(naturalLanguage);
        var prompt = PromptRedactor.Redact(
            "把下面的筛选需求转换为抓包显示过滤器表达式，只输出一行表达式，不要解释：\n" + naturalLanguage.Trim());
        var answer = await _engine.AskAsync(new AiQuestion(prompt), ct).ConfigureAwait(false);
        if (answer.FromAi)
        {
            var cleaned = CleanFilterText(answer.Text);
            if (cleaned.Length > 0)
            {
                return new FilterSuggestion(cleaned, FromAi: true, Rationale: $"由模型 {answer.Model ?? "未知"} 生成。");
            }
        }

        return new FilterSuggestion(
            deterministic.Filter,
            FromAi: false,
            answer.ErrorCode ?? LogEvents.AiProviderDegraded,
            deterministic.Rationale);
    }

    /// <summary>确定性关键词映射（中文 / 英文均可），无匹配时回退到 <c>tcp</c>。</summary>
    /// <param name="naturalLanguage">自然语言描述。</param>
    public static FilterSuggestion SuggestFilter(string naturalLanguage)
    {
        var text = (naturalLanguage ?? string.Empty).Trim().ToLowerInvariant();
        if (text.Length == 0)
        {
            return new FilterSuggestion("tcp", FromAi: false, Rationale: "描述为空，给出兜底协议建议：tcp（请按需调整）。");
        }

        if (ContainsAny(text, "5xx", "500", "502", "503", "服务端错误", "server error"))
        {
            return new FilterSuggestion("http.response.code >= 500", FromAi: false, Rationale: "命中关键词：5xx / 服务端错误 → 看 HTTP 5xx 响应。");
        }

        if (ContainsAny(text, "4xx", "404", "客户端错误", "client error"))
        {
            return new FilterSuggestion("http.response.code >= 400 && http.response.code < 500", FromAi: false, Rationale: "命中关键词：4xx / 客户端错误 → 看 HTTP 4xx 响应。");
        }

        if (ContainsAny(text, "重传", "retrans"))
        {
            return new FilterSuggestion("tcp.analysis.retransmission", FromAi: false, Rationale: "命中关键词：重传 → 看 TCP 重传。");
        }

        if (ContainsAny(text, "rst", "重置", "reset"))
        {
            return new FilterSuggestion("tcp.flags.reset == 1", FromAi: false, Rationale: "命中关键词：RST / 重置 → 看 TCP RST。");
        }

        if (ContainsAny(text, "syn", "握手"))
        {
            return new FilterSuggestion("tcp.flags.syn == 1", FromAi: false, Rationale: "命中关键词：SYN / 握手 → 看 TCP SYN。");
        }

        if (ContainsAny(text, "dns", "域名"))
        {
            return new FilterSuggestion("dns", FromAi: false, Rationale: "命中关键词：DNS / 域名 → 看 DNS 流量。");
        }

        if (ContainsAny(text, "tls", "https", "证书", "ssl"))
        {
            return new FilterSuggestion("tls", FromAi: false, Rationale: "命中关键词：TLS / HTTPS / 证书 → 看 TLS 流量。");
        }

        if (ContainsAny(text, "http", "网页", "请求", "响应"))
        {
            return new FilterSuggestion("http", FromAi: false, Rationale: "命中关键词：HTTP / 请求 / 响应 → 看 HTTP 流量。");
        }

        if (ContainsAny(text, "超时", "timeout", "慢"))
        {
            return new FilterSuggestion("tcp.analysis.retransmission", FromAi: false, Rationale: "命中关键词：超时 / 慢 → 先看重传线索。");
        }

        return new FilterSuggestion("tcp", FromAi: false, Rationale: "未命中具体关键词，给出兜底协议建议：tcp（请按需调整）。");
    }

    private static bool ContainsAny(string text, params string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string CleanFilterText(string? text)
    {
        var lines = (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var first = lines.FirstOrDefault(line => !line.StartsWith("```", StringComparison.Ordinal)) ?? string.Empty;
        return first.Trim().Trim('`', '"', ' ');
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "\n…（内容过长已截断）";

    private sealed class SettingsAiEngine : IAiEngine
    {
        private readonly AiProviderSettingsService _settings;

        public SettingsAiEngine(AiProviderSettingsService settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _settings = settings;
        }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) => _settings.AskAsync(question, ct);
    }
}
