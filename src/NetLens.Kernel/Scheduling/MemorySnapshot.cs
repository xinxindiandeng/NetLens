namespace NetLens.Kernel.Scheduling;

/// <summary>内存快照（诊断/策略输入；主文档 §3.6.1）。</summary>
/// <param name="Level">当前内存压力级别。</param>
/// <param name="TotalLimitBytes">总额度（字节）。</param>
/// <param name="TotalUsedBytes">总已用（字节）。</param>
/// <param name="LimitByKind">按用途限额。</param>
/// <param name="UsedByKind">按用途已用。</param>
/// <param name="RentedLeases">当前有效租约数。</param>
/// <param name="RejectedRentals">累计拒绝的租约申请数。</param>
public sealed record MemorySnapshot(
    MemoryPressureLevel Level,
    long TotalLimitBytes,
    long TotalUsedBytes,
    IReadOnlyDictionary<MemoryLeaseKind, long> LimitByKind,
    IReadOnlyDictionary<MemoryLeaseKind, long> UsedByKind,
    long RentedLeases,
    long RejectedRentals);
