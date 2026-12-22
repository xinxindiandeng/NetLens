namespace NetLens.Kernel.Scheduling;

/// <summary>每通道策略（由组合根注册覆盖默认值；主文档 §3.6.1）。</summary>
public sealed record LanePolicy
{
    /// <summary>通道。</summary>
    public WorkLane Lane { get; init; }

    /// <summary>最大并发数。</summary>
    public int MaxConcurrency { get; init; } = 1;

    /// <summary>队列容量（有界）。</summary>
    public int QueueCapacity { get; init; } = 64;

    /// <summary>执行载体。</summary>
    public ThreadingKind Threading { get; init; } = ThreadingKind.LimiterOnPool;

    /// <summary>是否按来源分配专用线程。</summary>
    public bool DedicatedPerSource { get; init; }

    /// <summary>队列满时的默认溢出策略。</summary>
    public WorkOverflowPolicy Overflow { get; init; } = WorkOverflowPolicy.Reject;

    /// <summary>默认单任务超时（默认 30 秒）。</summary>
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
