namespace NetLens.Services.Modification;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    /// <summary>中止指定轨迹的改包流程：解除回抓期望、写 Aborted 节点并更新轨迹状态。</summary>
    public async Task AbortAsync(Guid lineageId, string? reason, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var lineage = await _lineage.GetAsync(lineageId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "lineage.not_found", $"Lineage not found: {lineageId}."));
        var now = _clock.UtcNow;
        _correlator.DisarmLineage(lineageId);
        var node = new LineageNode(
            0,
            lineageId,
            LineageNodeKind.Failed,
            ModificationStage.Aborted,
            now,
            lineage.RootPacketId,
            lineage.RootExchangeId,
            null,
            null,
            lineage.Plan?.Plane ?? MutationPlane.RawPacket,
            lineage.Plan?.Channel,
            "改包中止",
            string.IsNullOrWhiteSpace(reason) ? "已中止" : reason,
            lineage.Plan?.Id.ToString("N"));
        await AppendNodeSafeAsync(node, ct).ConfigureAwait(false);
        await UpdateStateSafeAsync(lineageId, ModificationStage.Aborted, ct).ConfigureAwait(false);
        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.ModificationAborted,
            $"Modification aborted: lineage={lineageId}"));
        await PublishStageAsync(lineageId, lineage.Plan?.Id ?? Guid.Empty, ModificationStage.Aborted, null, now, ct).ConfigureAwait(false);
    }
}
