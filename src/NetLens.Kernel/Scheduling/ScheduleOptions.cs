namespace NetLens.Kernel.Scheduling;

/// <summary>一次调度请求参数（主文档 §3.6.1）。</summary>
public sealed record ScheduleOptions
{
    /// <summary>目标通道（默认 Interactive）。</summary>
    public WorkLane Lane { get; init; } = WorkLane.Interactive;

    /// <summary>同通道内优先级（默认 Normal）。</summary>
    public WorkPriority Priority { get; init; } = WorkPriority.Normal;

    /// <summary>任务名称（用于诊断与日志，不得含敏感信息）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>会话键（用于同会话串行/排序，可空）。</summary>
    public string? SessionKey { get; init; }

    /// <summary>流键（用于同流串行/排序，可空）。</summary>
    public string? FlowKey { get; init; }

    /// <summary>同 <see cref="SessionKey"/>/<see cref="FlowKey"/> 是否保持串行执行。</summary>
    public bool PreserveOrder { get; init; }

    /// <summary>单次执行超时（空表示使用通道策略默认值）。</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>排队等待超时（默认 2 秒；空表示不限）。</summary>
    public TimeSpan? QueueTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>队列满时的溢出策略（默认拒绝返回忙）。</summary>
    public WorkOverflowPolicy Overflow { get; init; } = WorkOverflowPolicy.Reject;

    /// <summary>是否必须先租到内存额度才执行（默认否）。</summary>
    public bool RequireLease { get; init; }

    /// <summary>预计内存字节数（用于准入与诊断）。</summary>
    public long EstimatedBytes { get; init; }
}
