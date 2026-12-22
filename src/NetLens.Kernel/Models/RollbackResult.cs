namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>回滚结果（主文档 §3.8.1）。</summary>
/// <param name="IsSuccess">是否成功。</param>
/// <param name="RollbackPointId">回滚点 ID（可空）。</param>
/// <param name="ComponentId">组件 ID（可空表示整体）。</param>
/// <param name="RestoredFiles">已恢复文件。</param>
/// <param name="RestartRequired">是否需要重启。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
/// <param name="At">完成时间。</param>
public sealed record RollbackResult(
    bool IsSuccess,
    Guid? RollbackPointId,
    string? ComponentId,
    IReadOnlyList<string> RestoredFiles,
    bool RestartRequired,
    ErrorInfo? Error,
    DateTimeOffset At);
