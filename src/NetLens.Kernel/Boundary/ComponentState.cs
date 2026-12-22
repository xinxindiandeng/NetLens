namespace NetLens.Kernel.Boundary;

/// <summary>组件生命周期状态（主文档 §3.7.1）。</summary>
public enum ComponentState
{
    /// <summary>尚未启动。</summary>
    NotStarted,

    /// <summary>启动中。</summary>
    Starting,

    /// <summary>就绪。</summary>
    Ready,

    /// <summary>降级运行。</summary>
    Degraded,

    /// <summary>重启中。</summary>
    Restarting,

    /// <summary>停止中。</summary>
    Stopping,

    /// <summary>已停止。</summary>
    Stopped,

    /// <summary>故障。</summary>
    Faulted,

    /// <summary>不兼容。</summary>
    Incompatible,
}
