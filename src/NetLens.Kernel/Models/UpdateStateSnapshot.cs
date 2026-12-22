namespace NetLens.Kernel.Models;

/// <summary>更新状态（SSOT，<c>updates/state.json</c>；主文档 §3.8.1）。</summary>
/// <param name="CurrentVersion">当前版本。</param>
/// <param name="PendingVersion">待生效版本（可空）。</param>
/// <param name="Stage">当前阶段。</param>
/// <param name="PendingPlanId">待生效计划 ID（可空）。</param>
/// <param name="LastRollbackPointId">最近回滚点 ID（可空）。</param>
/// <param name="LastCheckedAt">最近检查时间（可空）。</param>
/// <param name="LastCheckEtag">最近检查 ETag（可空）。</param>
/// <param name="ComponentVersions">组件版本表。</param>
/// <param name="History">更新历史（最近 20 条）。</param>
/// <param name="RollbackPoints">回滚点列表。</param>
public sealed record UpdateStateSnapshot(
    SemanticVersion CurrentVersion,
    string? PendingVersion,
    UpdateStage Stage,
    Guid? PendingPlanId,
    Guid? LastRollbackPointId,
    DateTimeOffset? LastCheckedAt,
    string? LastCheckEtag,
    IReadOnlyDictionary<string, string> ComponentVersions,
    IReadOnlyList<UpdateHistoryEntry> History,
    IReadOnlyList<UpdateRollbackPoint> RollbackPoints);
