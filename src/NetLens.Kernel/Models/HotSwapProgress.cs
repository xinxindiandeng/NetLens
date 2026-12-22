namespace NetLens.Kernel.Models;

/// <summary>热插拔进度（主文档 §19 辅助记录）。</summary>
/// <param name="Stage">当前阶段。</param>
/// <param name="ComponentId">组件 ID（可空）。</param>
/// <param name="Message">说明（可空）。</param>
public sealed record HotSwapProgress(
    HotSwapStage Stage,
    string? ComponentId = null,
    string? Message = null);
