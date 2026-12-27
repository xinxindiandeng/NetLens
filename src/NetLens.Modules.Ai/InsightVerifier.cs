namespace NetLens.Modules.Ai;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>单条洞察的证据校验结果（F105）。</summary>
/// <param name="Evidence">通过校验的证据（已去重）。</param>
/// <param name="Confidence">校验后的置信度（部分不符时已降权）。</param>
/// <param name="Dropped">是否剔除（一条有效证据都没有）。</param>
/// <param name="Downgraded">是否因部分引用无效 / 越界而降置信度。</param>
public sealed record InsightVerification(
    IReadOnlyList<EvidenceRef> Evidence,
    double Confidence,
    bool Dropped,
    bool Downgraded);

/// <summary>
/// 证据校验（F105 / §12.5 S8）：LLM 洞察逐条核对 <see cref="EvidenceCatalog"/>，规则：
/// 引用编号在目录内且落在本次分析范围内 → 采纳；全部无效 / 越界 → 剔除（防幻觉，不计入报告）；
/// 部分无效 / 越界 → 保留但置信度乘 <see cref="PartialMismatchFactor"/>（0.8）。只做判定，不解析 JSON、不联网、不写库。
/// ponytail: 未做「字段值逐项比对」——模型输出契约只给证据编号、不给字段值断言；要补需先扩展 JSON Schema。
/// </summary>
public static class InsightVerifier
{
    /// <summary>部分证据不符时的置信度折减系数。</summary>
    public const double PartialMismatchFactor = 0.8;

    /// <summary>校验一条洞察引用的证据编号。</summary>
    /// <param name="evidenceIds">模型给出的证据编号（可含重复 / 空串 / 不存在编号）。</param>
    /// <param name="confidence">模型自评置信度。</param>
    /// <param name="catalog">证据目录（唯一合法证据来源）。</param>
    /// <param name="scope">分析范围（可空；非空时越界证据按无效处理）。</param>
    public static InsightVerification Verify(
        IEnumerable<string> evidenceIds,
        double confidence,
        EvidenceCatalog catalog,
        AnalysisScope? scope = null)
    {
        ArgumentNullException.ThrowIfNull(evidenceIds);
        ArgumentNullException.ThrowIfNull(catalog);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new List<EvidenceRef>();
        var invalid = 0;
        foreach (var raw in evidenceIds)
        {
            var id = raw?.Trim();
            if (string.IsNullOrEmpty(id))
            {
                invalid++;
                continue;
            }

            if (!seen.Add(id))
            {
                continue;
            }

            if (!catalog.TryGet(id, out var evidence) || (scope is not null && !evidence.PointsTo(scope)))
            {
                invalid++;
                continue;
            }

            resolved.Add(evidence);
        }

        var normalized = Math.Clamp(double.IsNaN(confidence) ? 0d : confidence, 0d, 1d);
        return resolved.Count == 0
            ? new InsightVerification([], 0d, Dropped: true, Downgraded: false)
            : new InsightVerification(resolved, invalid == 0 ? normalized : normalized * PartialMismatchFactor, Dropped: false, Downgraded: invalid > 0);
    }
}
