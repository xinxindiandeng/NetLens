namespace NetLens.Kernel.Models;

/// <summary>更新进度（下载/校验/应用/热插拔；主文档 §3.8.1）。</summary>
/// <param name="Stage">当前阶段。</param>
/// <param name="ComponentId">组件 ID（可空）。</param>
/// <param name="BytesDone">已完成字节数。</param>
/// <param name="BytesTotal">总字节数。</param>
/// <param name="Percent">百分比（0–100）。</param>
/// <param name="Message">说明（可空）。</param>
/// <param name="Elapsed">已耗时。</param>
public sealed record UpdateProgress(
    UpdateStage Stage,
    string? ComponentId = null,
    long BytesDone = 0,
    long BytesTotal = 0,
    int Percent = 0,
    string? Message = null,
    TimeSpan Elapsed = default);
