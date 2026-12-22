namespace NetLens.Kernel.Models;

/// <summary>热插拔预检结果（主文档 §3.8.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="CanSwap">当前是否可切换。</param>
/// <param name="Mode">热插拔模式。</param>
/// <param name="Blockers">阻塞/告警项。</param>
/// <param name="ActiveLeases">活动租约数。</param>
/// <param name="RequiresRestart">是否需重启。</param>
/// <param name="RecommendedAction">建议动作（可空）。</param>
public sealed record HotSwapPreflight(
    string ComponentId,
    bool CanSwap,
    HotSwapMode Mode,
    IReadOnlyList<UpdateBlocker> Blockers,
    int ActiveLeases,
    bool RequiresRestart,
    string? RecommendedAction);
