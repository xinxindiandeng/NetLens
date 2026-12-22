namespace NetLens.Kernel.Boundary;

using NetLens.Kernel.Primitives;

/// <summary>组件健康快照（主文档 §3.7.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="State">生命周期状态。</param>
/// <param name="ProcessId">子进程 ID（可空）。</param>
/// <param name="Uptime">已运行时间。</param>
/// <param name="Restarts">重启次数。</param>
/// <param name="LastErrorAt">最近错误时间（可空）。</param>
/// <param name="LastError">最近错误（可空）。</param>
/// <param name="Metrics">边界指标。</param>
public sealed record ComponentHealth(
    string ComponentId,
    ComponentState State,
    int? ProcessId,
    TimeSpan Uptime,
    long Restarts,
    DateTimeOffset? LastErrorAt,
    ErrorInfo? LastError,
    BoundaryMetrics Metrics);
