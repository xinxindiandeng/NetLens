namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>更新结果（主文档 §3.8.1）。</summary>
/// <param name="IsSuccess">是否成功。</param>
/// <param name="FinalStage">最终阶段。</param>
/// <param name="Components">各组件结果。</param>
/// <param name="RestartRequired">是否需要重启。</param>
/// <param name="RestartScheduled">是否已安排重启。</param>
/// <param name="RollbackPointId">回滚点 ID（可空）。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
/// <param name="At">完成时间。</param>
public sealed record UpdateResult(
    bool IsSuccess,
    UpdateStage FinalStage,
    IReadOnlyList<UpdateComponentResult> Components,
    bool RestartRequired,
    bool RestartScheduled,
    Guid? RollbackPointId,
    ErrorInfo? Error,
    DateTimeOffset At);
