namespace NetLens.Kernel.Models;

/// <summary>脚本宿主可用性信息（不含脚本源码/凭据）。</summary>
/// <param name="Id">宿主标识（如 <c>roslyn</c> / <c>python</c> / <c>jint</c>）。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Available">当前宿主是否可用。</param>
/// <param name="Capabilities">能力说明（如超时、沙箱隔离）。</param>
/// <param name="UnavailableReason">不可用原因（可用时为 <c>null</c>）。</param>
public sealed record ScriptHostInfo(
    string Id,
    string DisplayName,
    bool Available,
    string Capabilities = "",
    string? UnavailableReason = null);
