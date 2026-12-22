namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>应用器占位实现：覆盖/局部文件事务与热插拔实际切换尚未实现，返回带结构化错误的失败结果。</summary>
public sealed class UnsupportedUpdateApplier : IUpdateApplier
{
    private readonly IClock _clock;

    /// <summary>创建应用器占位实现。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public UnsupportedUpdateApplier(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <inheritdoc />
    public Task<UpdateResult> ApplyAsync(UpdatePlan plan, UpdateApplyOptions options, IProgress<UpdateProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        _ = progress;
        var components = plan.Components
            .Select(static component => new UpdateComponentResult(component.ComponentId, null, component.Version.ToString(), false, false, false, false, null))
            .ToArray();
        return Task.FromResult(new UpdateResult(
            false,
            UpdateStage.Failed,
            components,
            plan.RequiresRestart,
            false,
            null,
            new ErrorInfo(ErrorKind.Unsupported, "update.applier_unsupported", "更新应用（覆盖/局部/热插拔文件事务）尚未实现。"),
            _clock.UtcNow));
    }
}
