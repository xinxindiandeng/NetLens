namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>回滚点管理/恢复/清理（主文档 §3.8.2）。</summary>
public interface IRollbackManager
{
    /// <summary>为更新计划创建回滚点。</summary>
    /// <param name="plan">更新计划。</param>
    /// <param name="backedUpFiles">已备份文件。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateRollbackPoint> CreateAsync(UpdatePlan plan, IReadOnlyList<string> backedUpFiles, CancellationToken ct);

    /// <summary>回滚到指定回滚点。</summary>
    /// <param name="rollbackPointId">回滚点 ID。</param>
    /// <param name="ct">取消令牌。</param>
    Task<RollbackResult> RollbackAsync(Guid rollbackPointId, CancellationToken ct);

    /// <summary>列出全部回滚点。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<IReadOnlyList<UpdateRollbackPoint>> ListAsync(CancellationToken ct);

    /// <summary>清理旧回滚点，返回清理数量。</summary>
    /// <param name="keep">保留最近条数（默认 3）。</param>
    /// <param name="maxAge">最大保留时长（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<int> PruneAsync(int keep = 3, TimeSpan? maxAge = null, CancellationToken ct = default);
}
