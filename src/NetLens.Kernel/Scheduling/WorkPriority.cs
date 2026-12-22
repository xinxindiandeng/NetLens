namespace NetLens.Kernel.Scheduling;

/// <summary>同一通道内的任务优先级（主文档 §16.4）。</summary>
public enum WorkPriority
{
    /// <summary>关键任务（不可丢弃）。</summary>
    Critical,

    /// <summary>高优先级。</summary>
    High,

    /// <summary>普通优先级（默认）。</summary>
    Normal,

    /// <summary>低优先级。</summary>
    Low,

    /// <summary>空闲优先级（仅背景/维护通道可用）。</summary>
    Idle,
}
