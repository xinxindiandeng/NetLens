namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>热插拔结果（主文档 §3.8.1）。</summary>
/// <param name="IsSuccess">是否成功。</param>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="FromVersion">原版本（可空）。</param>
/// <param name="ToVersion">目标版本（可空）。</param>
/// <param name="FinalStage">最终阶段。</param>
/// <param name="RolledBack">是否已回滚。</param>
/// <param name="Elapsed">耗时。</param>
/// <param name="Warnings">告警。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
public sealed record HotSwapResult(
    bool IsSuccess,
    string ComponentId,
    string? FromVersion,
    string? ToVersion,
    HotSwapStage FinalStage,
    bool RolledBack,
    TimeSpan Elapsed,
    IReadOnlyList<string> Warnings,
    ErrorInfo? Error);
