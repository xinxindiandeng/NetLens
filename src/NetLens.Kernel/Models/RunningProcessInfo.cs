namespace NetLens.Kernel.Models;

/// <summary>运行中进程快照（应用选择的原始数据；AppId 由 <see cref="AppIdentityFactory"/> 统一派生）。</summary>
/// <param name="Pid">进程 ID。</param>
/// <param name="Name">可执行文件名（如 <c>chrome.exe</c>）。</param>
/// <param name="Path">完整可执行文件路径（无权限或系统伪进程时为 <c>null</c>）。</param>
/// <param name="StartTimeUtc">进程启动时间（UTC，取不到时为 <c>null</c>）；用于拦截 PID 复用。</param>
/// <param name="ParentPid">父进程 ID（用于 <c>--children</c> 子进程树归属；未知为 0）。</param>
/// <param name="HasWindow">
/// 是否有可见顶层窗口（仅判断是否存在，不读取窗口标题文本；快照路径可不填，默认 <c>false</c>）。
/// 供应用选择器「仅前台窗口 / 含后台应用」近似过滤；最小化但保留窗口仍为 <c>true</c>。
/// </param>
/// <param name="IsElevated">进程令牌是否为提升态（管理员；查询失败时为 <c>false</c>，不抛异常）。</param>
/// <param name="Publisher">可执行文件的发布者（文件版本信息的公司名；读不到时为 <c>null</c>）。</param>
public sealed record RunningProcessInfo(
    int Pid,
    string Name,
    string? Path = null,
    DateTimeOffset? StartTimeUtc = null,
    int ParentPid = 0,
    bool HasWindow = false,
    bool IsElevated = false,
    string? Publisher = null)
{
    /// <summary>进程展示名：名称优先，缺失时回退 PID。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"pid:{Pid}" : Name;
}
