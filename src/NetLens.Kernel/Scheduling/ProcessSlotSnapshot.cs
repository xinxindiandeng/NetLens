namespace NetLens.Kernel.Scheduling;

/// <summary>进程槽位快照（诊断只读投影；主文档 §3.6.1）。</summary>
/// <param name="SlotKey">槽位键。</param>
/// <param name="Active">当前活跃进程数。</param>
/// <param name="Max">槽位上限。</param>
/// <param name="Restarts">累计重启次数。</param>
/// <param name="CircuitOpen">是否处于熔断状态。</param>
/// <param name="CpuMs">累计 CPU 毫秒数。</param>
/// <param name="PeakWorkingSetMB">峰值工作集（MB）。</param>
public sealed record ProcessSlotSnapshot(
    string SlotKey,
    int Active,
    int Max,
    int Restarts,
    bool CircuitOpen,
    double CpuMs,
    long PeakWorkingSetMB);
