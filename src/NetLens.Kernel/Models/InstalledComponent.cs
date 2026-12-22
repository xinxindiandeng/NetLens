namespace NetLens.Kernel.Models;

/// <summary>已安装组件条目（主文档 §19 辅助记录）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="Version">已安装版本。</param>
/// <param name="Kind">组件类别。</param>
/// <param name="ApplyMode">应用模式。</param>
/// <param name="HotSwap">热插拔能力。</param>
public sealed record InstalledComponent(
    string ComponentId,
    SemanticVersion Version,
    UpdateComponentKind Kind,
    UpdateApplyMode ApplyMode,
    HotSwapMode HotSwap);
