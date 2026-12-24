namespace NetLens.Services.Ai;

using NetLens.Kernel.Models;

/// <summary>离线启发式诊断的阈值配置（M13 §4.13，AI 不可用时的确定性回退）。</summary>
/// <param name="RetransmitRateWarning">重传率告警阈值（重传数 / 包数，缺省 5%）。</param>
/// <param name="RtoMsWarning">RTT 告警阈值（毫秒，缺省 300）。</param>
/// <param name="HttpServerErrorThreshold">单流 HTTP 5xx 告警条数（缺省 1）。</param>
/// <param name="MinExpertSeverity">纳入结论的最低专家等级（缺省 <see cref="ExpertSeverity.Warn"/>）。</param>
public sealed record HeuristicRuleSet(
    double RetransmitRateWarning = 0.05,
    double RtoMsWarning = 300,
    int HttpServerErrorThreshold = 1,
    ExpertSeverity MinExpertSeverity = ExpertSeverity.Warn);

/// <summary>一条诊断发现（带证据与建议过滤器）。</summary>
/// <param name="Id">发现标识（稳定，供 UI 折叠 / 测试断言）。</param>
/// <param name="Severity">等级。</param>
/// <param name="Summary">结论（中文）。</param>
/// <param name="Evidence">证据（指标值 / 状态码 / 专家摘要）。</param>
/// <param name="SuggestedFilter">建议显示过滤器（可空）。</param>
public sealed record DiagnosisFinding(
    string Id,
    ExpertSeverity Severity,
    string Summary,
    string? Evidence = null,
    string? SuggestedFilter = null);

/// <summary>单条流的诊断结论。</summary>
/// <param name="FlowId">流 Id。</param>
/// <param name="Severity">最高等级（无发现为 <see cref="ExpertSeverity.Chat"/>）。</param>
/// <param name="Summary">一句话结论。</param>
/// <param name="Findings">全部发现（按等级降序）。</param>
public sealed record FlowDiagnosis(
    long FlowId,
    ExpertSeverity Severity,
    string Summary,
    IReadOnlyList<DiagnosisFinding> Findings)
{
    /// <summary>是否发现问题。</summary>
    public bool HasFindings => Findings.Count > 0;
}

/// <summary>
/// 离线启发式诊断（M13 最小骨架）：只用流指标、专家信息与 HTTP 事务做确定性判断，
/// 不联网、不调用 LLM；规则命中与否都给出可读结论，供 AI 不可用时兜底。
/// </summary>
public sealed class HeuristicDiagnosisEngine
{
    private readonly HeuristicRuleSet _rules;

    /// <summary>构造引擎。</summary>
    /// <param name="rules">阈值配置（可空，用缺省）。</param>
    public HeuristicDiagnosisEngine(HeuristicRuleSet? rules = null) => _rules = rules ?? new HeuristicRuleSet();

    /// <summary>当前阈值配置。</summary>
    public HeuristicRuleSet Rules => _rules;

    /// <summary>诊断一条流。</summary>
    /// <param name="flow">流快照。</param>
    /// <param name="experts">该流的专家信息（可空集合）。</param>
    /// <param name="exchanges">该流的 HTTP 事务（可空集合）。</param>
    public FlowDiagnosis Diagnose(
        FlowSnapshot flow,
        IReadOnlyList<ExpertInfo>? experts = null,
        IReadOnlyList<Exchange>? exchanges = null)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var findings = new List<DiagnosisFinding>();
        var metrics = flow.Metrics;

        if (flow.Packets > 0 && metrics.Retransmissions / (double)flow.Packets > _rules.RetransmitRateWarning)
        {
            var rate = metrics.Retransmissions / (double)flow.Packets;
            findings.Add(new DiagnosisFinding(
                "tcp.retransmit",
                ExpertSeverity.Warn,
                $"重传率偏高（{rate:P1}）：链路丢包或对端处理慢",
                $"重传 {metrics.Retransmissions} / 包 {flow.Packets}",
                "tcp.analysis.flags"));
        }

        if (metrics.RttMs is { } rtt && rtt > _rules.RtoMsWarning)
        {
            findings.Add(new DiagnosisFinding(
                "tcp.rtt",
                ExpertSeverity.Note,
                $"RTT 偏高（{rtt:F0} ms）：关注慢链路或对端排队",
                $"RTT {rtt:F0} ms > 阈值 {_rules.RtoMsWarning:F0} ms"));
        }

        if (metrics.Resets > 0)
        {
            findings.Add(new DiagnosisFinding(
                "tcp.reset",
                ExpertSeverity.Warn,
                $"出现 {metrics.Resets} 次 RST：连接被对端或中间设备重置",
                $"RST {metrics.Resets}"));
        }

        foreach (var expert in experts ?? [])
        {
            if (expert.Severity < _rules.MinExpertSeverity)
            {
                continue;
            }

            findings.Add(new DiagnosisFinding(
                $"expert.{expert.Id}",
                expert.Severity,
                expert.Summary,
                expert.Detail ?? expert.Dissector,
                expert.SuggestedFilter));
        }

        var serverErrors = (exchanges ?? [])
            .Where(exchange => exchange.Response is { StatusCode: >= 500 })
            .ToList();
        if (serverErrors.Count >= _rules.HttpServerErrorThreshold)
        {
            var codes = string.Join("、", serverErrors.Select(exchange => exchange.Response!.StatusCode).Distinct().Order());
            findings.Add(new DiagnosisFinding(
                "http.5xx",
                ExpertSeverity.Error,
                $"服务端错误 {serverErrors.Count} 次（{codes}）：先看响应体与后端日志",
                $"5xx：{codes}",
                "http.response.code >= 500"));
        }

        var ordered = findings.OrderByDescending(finding => finding.Severity).ToList();
        var severity = ordered.Count == 0 ? ExpertSeverity.Chat : ordered[0].Severity;
        var summary = ordered.Count == 0
            ? $"流 {flow.Id} 未命中离线规则：指标与专家信息均正常。"
            : $"流 {flow.Id} 命中 {ordered.Count} 条规则，最高等级 {severity}：{ordered[0].Summary}";
        return new FlowDiagnosis(flow.Id, severity, summary, ordered);
    }
}
