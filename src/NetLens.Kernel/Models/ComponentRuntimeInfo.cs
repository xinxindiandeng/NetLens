namespace NetLens.Kernel.Models;

using NetLens.Kernel.Boundary;

/// <summary>组件运行态（版本/来源/租约/可热插拔性；主文档 §3.8.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Kind">组件类别。</param>
/// <param name="Version">当前版本。</param>
/// <param name="PreviousVersion">上一个版本（可空）。</param>
/// <param name="HotSwap">热插拔能力。</param>
/// <param name="State">组件运行状态。</param>
/// <param name="CanHotSwapNow">当前是否可热插拔。</param>
/// <param name="BlockedReason">阻塞原因（可空）。</param>
/// <param name="ActiveLeases">活动租约数。</param>
/// <param name="LoadedFromPath">加载来源路径（可空）。</param>
/// <param name="LoadedAt">加载时间（可空）。</param>
public sealed record ComponentRuntimeInfo(
    string ComponentId,
    string DisplayName,
    UpdateComponentKind Kind,
    string Version,
    string? PreviousVersion,
    HotSwapMode HotSwap,
    ComponentState State,
    bool CanHotSwapNow,
    string? BlockedReason,
    int ActiveLeases,
    string? LoadedFromPath,
    DateTimeOffset? LoadedAt);
