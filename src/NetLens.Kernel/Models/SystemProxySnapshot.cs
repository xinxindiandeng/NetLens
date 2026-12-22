namespace NetLens.Kernel.Models;

/// <summary>修改系统代理前的快照，用于恢复原设置（不记录任何凭据）。</summary>
/// <param name="Previous">修改前的代理设置（原本未启用时可能为 <c>null</c>）。</param>
/// <param name="WasEnabled">修改前系统代理是否处于启用状态。</param>
/// <param name="At">记录时间。</param>
public sealed record SystemProxySnapshot(
    SystemProxySettings? Previous,
    bool WasEnabled,
    DateTimeOffset At);
