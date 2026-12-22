namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>应用计划（局部/热插拔/交给 Updater；主文档 §3.8.2）。</summary>
public interface IUpdateApplier
{
    /// <summary>应用更新计划。</summary>
    /// <param name="plan">更新计划。</param>
    /// <param name="options">应用选项。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateResult> ApplyAsync(UpdatePlan plan, UpdateApplyOptions options, IProgress<UpdateProgress>? progress, CancellationToken ct);
}
