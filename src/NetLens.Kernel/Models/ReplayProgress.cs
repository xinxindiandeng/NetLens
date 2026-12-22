namespace NetLens.Kernel.Models;

/// <summary>重放进度（每处理完一个目标回调一次）。</summary>
/// <param name="Completed">已处理目标数。</param>
/// <param name="Total">计划处理的目标总数（已截断后的实际数量）。</param>
/// <param name="TargetId">刚处理的目标 ID（包 ID 或事务 ID）。</param>
/// <param name="Succeeded">该目标是否成功。</param>
/// <param name="Error">失败原因（成功为 <c>null</c>）。</param>
public sealed record ReplayProgress(
    int Completed,
    int Total,
    long TargetId,
    bool Succeeded,
    string? Error = null);
