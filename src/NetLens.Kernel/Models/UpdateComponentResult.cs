namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>单组件更新结果（主文档 §3.8.1）。</summary>
/// <param name="ComponentId">组件 ID。</param>
/// <param name="FromVersion">原版本（可空）。</param>
/// <param name="ToVersion">目标版本（可空）。</param>
/// <param name="Applied">是否已应用。</param>
/// <param name="HotSwapped">是否已热插拔。</param>
/// <param name="PendingRestart">是否待重启生效。</param>
/// <param name="RolledBack">是否已回滚。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
public sealed record UpdateComponentResult(
    string ComponentId,
    string? FromVersion,
    string? ToVersion,
    bool Applied,
    bool HotSwapped,
    bool PendingRestart,
    bool RolledBack,
    ErrorInfo? Error);
