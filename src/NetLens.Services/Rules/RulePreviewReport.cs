namespace NetLens.Services.Rules;

/// <summary>规则试跑报告（只评估、不改真实流量）：事务数、命中事务数、修改处数与变更摘要。</summary>
/// <param name="Exchanges">参与试跑的事务数。</param>
/// <param name="MatchedExchanges">至少命中一条事务的规则所属事务数。</param>
/// <param name="Mutations">产生的修改处数（请求 + 响应阶段合计）。</param>
/// <param name="Elapsed">试跑耗时。</param>
/// <param name="Summaries">变更摘要（去重、最多 20 条）。</param>
/// <param name="UnavailableReason">不可用原因（重写引擎未接入时非空）。</param>
public sealed record RulePreviewReport(
    int Exchanges,
    int MatchedExchanges,
    int Mutations,
    TimeSpan Elapsed,
    IReadOnlyList<string> Summaries,
    string? UnavailableReason = null)
{
    /// <summary>是否可以试跑（重写引擎已接入）。</summary>
    public bool IsAvailable => UnavailableReason is null;
}
