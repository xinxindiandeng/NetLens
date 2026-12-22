namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>启动 <c>NetLens.Updater</c> 的结果（主文档 §19 辅助记录）。</summary>
/// <param name="Launched">是否已启动。</param>
/// <param name="ProcessId">子进程 ID（未启动时为空）。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
public sealed record UpdaterLaunchResult(
    bool Launched,
    int? ProcessId,
    ErrorInfo? Error);
