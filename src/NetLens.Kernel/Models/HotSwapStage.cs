namespace NetLens.Kernel.Models;

/// <summary>热插拔阶段（主文档 §3.8.1）。</summary>
public enum HotSwapStage
{
    /// <summary>已请求。</summary>
    Requested,

    /// <summary>预检。</summary>
    Preflight,

    /// <summary>静默（停新租约/请求）。</summary>
    Quiescing,

    /// <summary>排空进行中任务。</summary>
    Draining,

    /// <summary>切换版本。</summary>
    Swapping,

    /// <summary>启动新版本。</summary>
    Starting,

    /// <summary>验证健康。</summary>
    Verifying,

    /// <summary>已提交。</summary>
    Committed,

    /// <summary>已回滚。</summary>
    RolledBack,

    /// <summary>失败。</summary>
    Failed,
}
