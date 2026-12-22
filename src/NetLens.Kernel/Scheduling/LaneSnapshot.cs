namespace NetLens.Kernel.Scheduling;

/// <summary>通道运行快照（诊断面板只读投影；主文档 §3.6.1）。</summary>
/// <param name="Lane">通道。</param>
/// <param name="Queued">当前排队数。</param>
/// <param name="Active">当前执行数。</param>
/// <param name="MaxConcurrency">最大并发数。</param>
/// <param name="CompletedTotal">累计完成数。</param>
/// <param name="RejectedTotal">累计拒绝数。</param>
/// <param name="P95WaitMs">等待时间 P95（毫秒）。</param>
/// <param name="P95RunMs">执行时间 P95（毫秒）。</param>
public sealed record LaneSnapshot(
    WorkLane Lane,
    int Queued,
    int Active,
    int MaxConcurrency,
    long CompletedTotal,
    long RejectedTotal,
    double P95WaitMs,
    double P95RunMs);
