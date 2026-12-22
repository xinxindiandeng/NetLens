namespace NetLens.Kernel.Models;

/// <summary>更新计划（干跑产物，可持久化；主文档 §3.8.1）。</summary>
/// <param name="PlanId">计划 ID。</param>
/// <param name="TargetVersion">目标版本。</param>
/// <param name="Mode">应用模式。</param>
/// <param name="Components">组件条目。</param>
/// <param name="Files">文件条目。</param>
/// <param name="DownloadBytes">预计下载字节数。</param>
/// <param name="RequiredDiskBytes">所需磁盘字节数。</param>
/// <param name="RequiresRestart">是否需要重启。</param>
/// <param name="CanHotSwap">是否可热插拔。</param>
/// <param name="Blockers">阻塞/告警项。</param>
/// <param name="Warnings">告警文本。</param>
/// <param name="CreatedAt">创建时间。</param>
public sealed record UpdatePlan(
    Guid PlanId,
    SemanticVersion TargetVersion,
    UpdateApplyMode Mode,
    IReadOnlyList<UpdateComponentEntry> Components,
    IReadOnlyList<UpdateFileEntry> Files,
    long DownloadBytes,
    long RequiredDiskBytes,
    bool RequiresRestart,
    bool CanHotSwap,
    IReadOnlyList<UpdateBlocker> Blockers,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CreatedAt)
{
    /// <summary>是否存在阻塞级项。</summary>
    public bool IsBlocked => Blockers.Any(static blocker => blocker.Severity == UpdateBlockerSeverity.Blocker);
}
