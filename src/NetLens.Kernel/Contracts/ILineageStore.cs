namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>轨迹/改包记录持久化契约（实现位于 <c>Modules.Storage</c>）。</summary>
public interface ILineageStore
{
    /// <summary>确保轨迹存在（已存在返回原 ID，否则按种子写入）；返回轨迹 ID。</summary>
    /// <param name="seed">轨迹种子。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<Guid> EnsureLineageAsync(TrafficLineage seed, CancellationToken ct);

    /// <summary>追加节点并返回节点 ID。</summary>
    /// <param name="node">轨迹节点。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<long> AppendNodeAsync(LineageNode node, CancellationToken ct);

    /// <summary>追加回抓边并返回边 ID。</summary>
    /// <param name="link">回抓关联边。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<long> LinkAsync(RecaptureLink link, CancellationToken ct);

    /// <summary>更新回抓边的已验证标记。</summary>
    /// <param name="linkId">边 ID。</param>
    /// <param name="isVerified">是否已验证。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask VerifyLinkAsync(long linkId, bool isVerified, CancellationToken ct);

    /// <summary>更新轨迹当前阶段。</summary>
    /// <param name="lineageId">轨迹 ID。</param>
    /// <param name="state">阶段。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask UpdateStateAsync(Guid lineageId, ModificationStage state, CancellationToken ct);

    /// <summary>按 ID 取轨迹。</summary>
    /// <param name="lineageId">轨迹 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<TrafficLineage?> GetAsync(Guid lineageId, CancellationToken ct);

    /// <summary>按包 ID 定位轨迹。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<TrafficLineage?> FindByPacketAsync(long packetId, CancellationToken ct);

    /// <summary>按应用会话 ID 定位轨迹。</summary>
    /// <param name="exchangeId">会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<TrafficLineage?> FindByExchangeAsync(long exchangeId, CancellationToken ct);

    /// <summary>按条件查询轨迹（按更新时间降序）。</summary>
    /// <param name="query">查询条件。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<TrafficLineage>> QueryAsync(LineageQuery query, CancellationToken ct);

    /// <summary>保存改包持久化记录。</summary>
    /// <param name="record">改包记录。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SaveModificationAsync(ModificationRecord record, CancellationToken ct);

    /// <summary>保存分析洞察（按会话归档，可空表示未关联会话）；默认实现丢弃。</summary>
    /// <param name="sessionId">会话 ID（可空）。</param>
    /// <param name="insights">洞察列表。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SaveInsightsAsync(long? sessionId, IReadOnlyList<AnalysisInsight> insights, CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>读取分析洞察（按会话，最近优先）；默认实现返回空。</summary>
    /// <param name="sessionId">会话 ID（可空）。</param>
    /// <param name="limit">最多返回条数。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<AnalysisInsight>> LoadInsightsAsync(long? sessionId, int limit, CancellationToken ct) =>
        ValueTask.FromResult<IReadOnlyList<AnalysisInsight>>([]);
}
