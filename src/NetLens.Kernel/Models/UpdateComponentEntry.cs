namespace NetLens.Kernel.Models;

/// <summary>组件条目（模块/Worker/Helper/知识包/插件/语言/主题/规则；主文档 §3.8.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Kind">组件类别。</param>
/// <param name="Version">目标版本。</param>
/// <param name="ApplyMode">应用模式。</param>
/// <param name="HotSwap">热插拔能力。</param>
/// <param name="IsOptional">是否可选组件。</param>
/// <param name="RuntimeIdentifier">运行时标识（可空）。</param>
/// <param name="SizeBytes">体积（字节）。</param>
/// <param name="Sha256">SHA-256（可空）。</param>
/// <param name="MinHostVersion">最低宿主版本（可空）。</param>
/// <param name="Dependencies">依赖组件 ID。</param>
public sealed record UpdateComponentEntry(
    string ComponentId,
    string DisplayName,
    UpdateComponentKind Kind,
    SemanticVersion Version,
    UpdateApplyMode ApplyMode,
    HotSwapMode HotSwap,
    bool IsOptional,
    string? RuntimeIdentifier,
    long SizeBytes,
    string? Sha256,
    SemanticVersion? MinHostVersion,
    IReadOnlyList<string> Dependencies);
