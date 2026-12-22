namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>更新状态/历史持久化（SSOT；主文档 §3.8.2）。</summary>
public interface IUpdateStateStore
{
    /// <summary>加载更新状态。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateStateSnapshot> LoadAsync(CancellationToken ct);

    /// <summary>保存更新状态。</summary>
    /// <param name="state">状态快照。</param>
    /// <param name="ct">取消令牌。</param>
    Task SaveAsync(UpdateStateSnapshot state, CancellationToken ct);

    /// <summary>追加一条更新历史。</summary>
    /// <param name="entry">历史条目。</param>
    /// <param name="ct">取消令牌。</param>
    Task AppendHistoryAsync(UpdateHistoryEntry entry, CancellationToken ct);

    /// <summary>启动时恢复未完成 journal 后的状态。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateStateSnapshot> RecoverAsync(CancellationToken ct);

    /// <summary>加载更新设置（不存在返回默认设置）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<UpdateSettings> LoadSettingsAsync(CancellationToken ct);

    /// <summary>保存更新设置。</summary>
    /// <param name="settings">更新设置。</param>
    /// <param name="ct">取消令牌。</param>
    Task SaveSettingsAsync(UpdateSettings settings, CancellationToken ct);
}
