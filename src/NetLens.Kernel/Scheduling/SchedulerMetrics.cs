namespace NetLens.Kernel.Scheduling;

/// <summary>调度汇总指标（诊断只读快照；主文档 §3.6.1）。</summary>
/// <param name="At">采样时间。</param>
/// <param name="Lanes">各通道快照。</param>
/// <param name="MemoryPressureEvents">累计内存压力级别变化次数。</param>
/// <param name="ProcessSlotsUsed">当前占用的子进程槽位总数。</param>
public sealed record SchedulerMetrics(
    DateTimeOffset At,
    IReadOnlyList<LaneSnapshot> Lanes,
    long MemoryPressureEvents,
    int ProcessSlotsUsed);
