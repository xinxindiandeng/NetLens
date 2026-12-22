namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>下载/解压/暂存到暂存区并校验后的结果（主文档 §19 辅助记录）。</summary>
/// <param name="PlanId">计划 ID。</param>
/// <param name="IsStaged">是否暂存成功。</param>
/// <param name="Bytes">暂存字节数。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
public sealed record UpdateStagingResult(
    Guid PlanId,
    bool IsStaged,
    long Bytes,
    int FileCount,
    ErrorInfo? Error);
