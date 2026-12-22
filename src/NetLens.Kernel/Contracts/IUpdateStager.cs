namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>下载/解压到暂存区并校验（主文档 §3.8.2）。</summary>
public interface IUpdateStager
{
    /// <summary>按计划暂存更新包。</summary>
    /// <param name="plan">更新计划。</param>
    /// <param name="progress">进度回调（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateStagingResult> StageAsync(UpdatePlan plan, IProgress<UpdateProgress>? progress, CancellationToken ct);

    /// <summary>清理指定计划的暂存区。</summary>
    /// <param name="planId">计划 ID。</param>
    /// <param name="ct">取消令牌。</param>
    Task CleanupAsync(Guid planId, CancellationToken ct);
}
