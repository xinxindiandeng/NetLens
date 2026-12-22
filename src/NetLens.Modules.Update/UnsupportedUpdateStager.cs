namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>暂存器占位实现：下载/安全解压/暂存校验尚未实现，返回带结构化错误的失败结果。</summary>
public sealed class UnsupportedUpdateStager : IUpdateStager
{
    /// <inheritdoc />
    public Task<UpdateStagingResult> StageAsync(UpdatePlan plan, IProgress<UpdateProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ct.ThrowIfCancellationRequested();
        _ = progress;
        return Task.FromResult(new UpdateStagingResult(
            plan.PlanId,
            false,
            0,
            0,
            new ErrorInfo(ErrorKind.Unsupported, "update.stager_unsupported", "下载与暂存管线尚未实现：需先接入更新下载器与安全解压。")));
    }

    /// <inheritdoc />
    public Task CleanupAsync(Guid planId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _ = planId;
        return Task.CompletedTask;
    }
}
