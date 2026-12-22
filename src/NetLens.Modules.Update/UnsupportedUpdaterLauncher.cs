namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>Updater 启动器占位实现：<c>NetLens.Updater</c> 尚未随本构建分发，启动返回结构化不可用错误。</summary>
public sealed class UnsupportedUpdaterLauncher : IUpdaterLauncher
{
    /// <inheritdoc />
    public Task<UpdaterLaunchResult> LaunchAsync(UpdaterApplyRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new UpdaterLaunchResult(
            false,
            null,
            new ErrorInfo(ErrorKind.Unsupported, "update.updater_unavailable", "NetLens.Updater 尚未随本构建分发，无法安排事务应用与重启。")));
    }

    /// <inheritdoc />
    public Task<bool> IsUpdaterAvailableAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var exists = File.Exists(Path.Combine(AppContext.BaseDirectory, "NetLens.Updater.exe"))
            || File.Exists(Path.Combine(AppContext.BaseDirectory, "NetLens.Updater"));
        return Task.FromResult(exists);
    }
}
