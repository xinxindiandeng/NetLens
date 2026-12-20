namespace NetLens.Kernel.Models;

/// <summary>运行中进程快照（应用选择的原始数据；AppId 由 <see cref="AppIdentityFactory"/> 统一派生）。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">可执行文件名（如 <c>chrome.exe</c>）。</param>
/// <param name="Path">完整可执行文件路径（无权限或系统伪进程时为 <c>null</c>）。</param>
/// <param name="StartTimeUtc">进程启动时间（UTC，取不到时为 <c>null</c>）；用于拦截 PID 复用。</param>
/// <param name="ParentPid">父进程 ID（用于 <c>--children</c> 子进程树归属；未知为 0）。</param>
public sealed record RunningProcessInfo(
    int Pid,
    string Name,
    string? Path = null,
    DateTimeOffset? StartTimeUtc = null,
    int ParentPid = 0)
{
    /// <summary>进程展示名：名称优先，缺失时回退 PID。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"pid:{Pid}" : Name;
}
