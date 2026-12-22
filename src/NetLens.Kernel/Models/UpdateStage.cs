namespace NetLens.Kernel.Models;

/// <summary>更新流程阶段（主文档 §3.8.1）。</summary>
public enum UpdateStage
{
    /// <summary>空闲。</summary>
    Idle,

    /// <summary>检查版本源。</summary>
    Checking,

    /// <summary>发现新版本。</summary>
    Available,

    /// <summary>生成计划。</summary>
    Planning,

    /// <summary>下载。</summary>
    Downloading,

    /// <summary>校验。</summary>
    Verifying,

    /// <summary>暂存就绪。</summary>
    Staging,

    /// <summary>应用。</summary>
    Applying,

    /// <summary>热插拔切换中。</summary>
    HotSwapping,

    /// <summary>等待重启生效。</summary>
    RestartPending,

    /// <summary>回滚中。</summary>
    RollingBack,

    /// <summary>已完成。</summary>
    Completed,

    /// <summary>失败。</summary>
    Failed,

    /// <summary>已推迟（退出时/重启后应用）。</summary>
    Deferred,
}
