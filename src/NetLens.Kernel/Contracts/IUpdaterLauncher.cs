namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>启动 <c>NetLens.Updater</c> 事务应用器（主文档 §3.8.2）。</summary>
public interface IUpdaterLauncher
{
    /// <summary>启动 Updater 进程。</summary>
    /// <param name="request">启动请求。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdaterLaunchResult> LaunchAsync(UpdaterApplyRequest request, CancellationToken ct);

    /// <summary>Updater 可执行文件是否可用。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<bool> IsUpdaterAvailableAsync(CancellationToken ct);
}
