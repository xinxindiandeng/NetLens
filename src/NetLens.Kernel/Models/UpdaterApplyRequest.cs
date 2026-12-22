namespace NetLens.Kernel.Models;

/// <summary>传给 <c>NetLens.Updater</c> 的计划文件描述（主文档 §3.8.1）。</summary>
/// <param name="PlanId">计划 ID。</param>
/// <param name="PlanPath">计划文件路径。</param>
/// <param name="InstallRoot">安装根目录。</param>
/// <param name="RestartExecutable">重启可执行文件（可空）。</param>
/// <param name="WaitProcessId">等待退出的主进程 ID。</param>
/// <param name="Relaunch">退出后是否重新拉起。</param>
/// <param name="ElevateIfRequired">必要时是否提权。</param>
/// <param name="JournalPath">日志文件路径。</param>
public sealed record UpdaterApplyRequest(
    Guid PlanId,
    string PlanPath,
    string InstallRoot,
    string? RestartExecutable,
    int WaitProcessId,
    bool Relaunch,
    bool ElevateIfRequired,
    string JournalPath);
