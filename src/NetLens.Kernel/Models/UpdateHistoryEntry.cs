namespace NetLens.Kernel.Models;

/// <summary>更新历史条目（保留最近 20 条；主文档 §3.8.1）。</summary>
/// <param name="Id">记录 ID。</param>
/// <param name="From">原版本。</param>
/// <param name="To">目标版本。</param>
/// <param name="Mode">应用模式。</param>
/// <param name="FinalStage">最终阶段。</param>
/// <param name="At">完成时间。</param>
/// <param name="RolledBack">是否已回滚。</param>
/// <param name="ErrorCode">错误码（可空）。</param>
public sealed record UpdateHistoryEntry(
    Guid Id,
    SemanticVersion From,
    SemanticVersion To,
    UpdateApplyMode Mode,
    UpdateStage FinalStage,
    DateTimeOffset At,
    bool RolledBack,
    string? ErrorCode);
