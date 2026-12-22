namespace NetLens.Kernel.Models;

/// <summary>重放汇总（包重放 / 会话重放共用）。</summary>
/// <param name="Requested">请求的目标数量。</param>
/// <param name="Attempted">实际尝试的目标数量（不含截断跳过）。</param>
/// <param name="Succeeded">成功的目标数量。</param>
/// <param name="Failed">失败的目标数量。</param>
/// <param name="Skipped">因截断或缺少必要条件而跳过的目标数量。</param>
/// <param name="BytesSent">累计成功写入的字节数。</param>
/// <param name="Elapsed">耗时。</param>
/// <param name="Truncated">是否因 <see cref="ReplayOptions.MaxPackets"/> 截断。</param>
/// <param name="FailedIds">失败或跳过的目标 ID 列表。</param>
/// <param name="Warning">降级/部分失败说明。</param>
public sealed record ReplaySummary(
    int Requested,
    int Attempted,
    int Succeeded,
    int Failed,
    int Skipped,
    long BytesSent,
    TimeSpan Elapsed,
    bool Truncated,
    IReadOnlyList<long> FailedIds,
    string? Warning = null);
