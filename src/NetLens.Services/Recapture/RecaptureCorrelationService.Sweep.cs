namespace NetLens.Services.Recapture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class RecaptureCorrelationService
{
    /// <summary>清扫过期未命中的期望：移除并写 Expired 节点、更新轨迹状态；返回过期期望数量。</summary>
    public async Task<int> SweepExpiredAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.UtcNow;
        var expired = new List<RecaptureExpectation>();
        lock (_gate)
        {
            for (var i = _watches.Count - 1; i >= 0; i--)
            {
                if (_watches[i].ExpiresAt <= now)
                {
                    expired.Add(_watches[i]);
                    _matchCounts.Remove(_watches[i].Id);
                    _watches.RemoveAt(i);
                }
            }

            _totalExpired += expired.Count;
        }

        if (expired.Count == 0)
        {
            return 0;
        }

        var seen = new HashSet<Guid>();
        foreach (var expectation in expired)
        {
            if (seen.Add(expectation.LineageId))
            {
                await ExpireLineageAsync(expectation, now, ct).ConfigureAwait(false);
            }
        }

        return expired.Count;
    }

    private async Task ExpireLineageAsync(RecaptureExpectation expectation, DateTimeOffset now, CancellationToken ct)
    {
        var node = new LineageNode(
            0,
            expectation.LineageId,
            LineageNodeKind.Expired,
            ModificationStage.Expired,
            now,
            expectation.OriginPacketId,
            expectation.OriginExchangeId,
            null,
            null,
            expectation.Plane,
            expectation.Channel,
            "未回抓（Expired）",
            "回抓期望窗口到期未命中。",
            null,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["reason"] = "expired" });
        try
        {
            node = node with { Id = await _store.AppendNodeAsync(node, ct).ConfigureAwait(false) };
            await _store.UpdateStateAsync(expectation.LineageId, ModificationStage.Expired, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailure("SweepExpired", ex);
            return;
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Warn,
            Category,
            LogEvents.RecaptureExpired,
            $"Recapture expired: lineage={expectation.LineageId}"));
        if (_events is not null)
        {
            await _events.PublishAsync(
                new LineageUpdatedEvent(
                    expectation.LineageId,
                    new LineageUpdate(expectation.LineageId, node, null, ModificationStage.Expired, now),
                    now),
                ct).ConfigureAwait(false);
        }
    }
}
