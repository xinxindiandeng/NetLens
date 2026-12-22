namespace NetLens.Kernel.Models;

/// <summary>应用选项（主文档 §3.8.1）。</summary>
/// <param name="Mode">应用模式。</param>
/// <param name="ComponentIds">目标组件 ID（空表示计划内全部）。</param>
/// <param name="DryRun">是否仅演练不落地。</param>
/// <param name="RestartNow">是否立即重启（默认是）。</param>
/// <param name="Force">是否强制。</param>
/// <param name="KeepBackup">是否保留备份（默认是）。</param>
/// <param name="DrainTimeout">排空超时（可空）。</param>
public sealed record UpdateApplyOptions(
    UpdateApplyMode Mode,
    IReadOnlyList<string>? ComponentIds = null,
    bool DryRun = false,
    bool RestartNow = true,
    bool Force = false,
    bool KeepBackup = true,
    TimeSpan? DrainTimeout = null);
