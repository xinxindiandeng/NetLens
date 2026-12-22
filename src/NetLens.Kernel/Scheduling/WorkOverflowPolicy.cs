namespace NetLens.Kernel.Scheduling;

/// <summary>调度队列满时的溢出策略（主文档 §3.6.1 / §16.4）。</summary>
public enum WorkOverflowPolicy
{
    /// <summary>等待队列空位（仅非实时调用方可使用）。</summary>
    Wait,

    /// <summary>立即拒绝并返回忙（默认）。</summary>
    Reject,

    /// <summary>丢弃队列中优先级最低的最旧任务后再入队（仅 Background/Maintenance）。</summary>
    DropOldestLowest,
}
