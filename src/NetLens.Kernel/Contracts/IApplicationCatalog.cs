namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>运行中进程枚举契约（应用选择的数据来源；平台实现由抓包模块提供，服务/CLI 只依赖本契约）。</summary>
public interface IApplicationCatalog
{
    /// <summary>枚举能力是否可用；不可用时给出面向用户的原因（非 Windows 平台等）。</summary>
    bool IsAvailable(out string? reason);

    /// <summary>返回当前运行中的进程快照（顺序不保证；不可用时返回空列表）。</summary>
    IReadOnlyList<RunningProcessInfo> ListProcesses();

    /// <summary>
    /// 返回轻量进程列表（仅 PID/名称/父 PID，不读取路径与启动时间；用于抓包热路径的高频目标刷新）。
    /// 默认回退到完整列表，平台实现可覆写以降低系统调用开销。
    /// </summary>
    IReadOnlyList<RunningProcessInfo> ListProcessesBasic() => ListProcesses();

    /// <summary>
    /// 读取单个进程的完整路径与启动时间（按需补充短命进程的归属/固定实例校验）；不支持或进程不可访问时返回 <c>null</c>。
    /// </summary>
    RunningProcessInfo? TryDescribe(int pid) => null;
}
