namespace NetLens.Services.Modification;

using NetLens.Kernel.Events;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class ModificationService
{
    private async Task<Guid> EnsurePlanLineageAsync(ModificationPlan plan, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var seedId = Guid.NewGuid();
        var seedPlan = plan with { LineageId = seedId };
        var seed = new TrafficLineage(
            seedId,
            plan.SessionId ?? 0,
            $"改包计划 {plan.Channel}",
            plan.SourcePacketId,
            plan.SourceExchangeId,
            ModificationStage.Planned,
            [],
            [],
            seedPlan,
            [],
            now,
            now);
        try
        {
            return await _lineage.EnsureLineageAsync(seed, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed("EnsureLineage", ex);
            return seedId;
        }
    }

    private async Task PersistSuccessAsync(
        ModificationPlan plan,
        Guid lineageId,
        ModificationPreview? preview,
        ModificationExecutionResult result,
        ModificationStage stage,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var modified = new LineageNode(
            0,
            lineageId,
            LineageNodeKind.Modified,
            ModificationStage.Applied,
            now,
            plan.SourcePacketId,
            plan.SourceExchangeId,
            null,
            null,
            plan.Plane,
            plan.Channel,
            "改包应用",
            preview?.DiffSummary,
            plan.Id.ToString("N"));
        await AppendNodeSafeAsync(modified, ct).ConfigureAwait(false);
        var releaseKind = stage == ModificationStage.Sent ? LineageNodeKind.Sent : LineageNodeKind.Released;
        var released = new LineageNode(
            0,
            lineageId,
            releaseKind,
            stage,
            now,
            plan.SourcePacketId,
            plan.SourceExchangeId,
            null,
            null,
            plan.Plane,
            plan.Channel,
            stage == ModificationStage.Sent ? "已发送" : "已放行",
            $"通道 {plan.Channel}",
            plan.Id.ToString("N"));
        await AppendNodeSafeAsync(released, ct).ConfigureAwait(false);
        await UpdateStateSafeAsync(lineageId, stage, ct).ConfigureAwait(false);
        var record = new ModificationRecord(
            Guid.NewGuid(),
            lineageId,
            plan.Id,
            plan.RuleId,
            null,
            now,
            plan.Plane,
            stage,
            preview?.OriginalLength ?? 0,
            preview?.ModifiedLength ?? 0,
            preview?.DiffSummary ?? "改包执行",
            null,
            null,
            null,
            null);
        await SaveModificationSafeAsync(record, ct).ConfigureAwait(false);
        if (_events is not null)
        {
            try
            {
                await _events.PublishAsync(
                    new LineageUpdatedEvent(
                        lineageId,
                        new LineageUpdate(lineageId, released, null, stage, now),
                        now),
                    ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NetLensException or InvalidOperationException)
            {
                LogPersistFailed("PublishLineageUpdated", ex);
            }
        }
    }
}
