namespace NetLens.Kernel.Scheduling;

/// <summary>内存压力级别（主文档 §16.3；由 <c>IMemoryGovernor</c> 计算，<c>RuntimeSchedulerService</c> 据此回缩）。</summary>
public enum MemoryPressureLevel
{
    /// <summary>正常。</summary>
    Normal,

    /// <summary>偏高：回缩缓存/降低批次。</summary>
    Elevated,

    /// <summary>临界：暂停非必需后台并回缩索引/缓冲。</summary>
    Critical,

    /// <summary>紧急：拒绝新后台任务，优先保障抓包与存储。</summary>
    Emergency,
}
