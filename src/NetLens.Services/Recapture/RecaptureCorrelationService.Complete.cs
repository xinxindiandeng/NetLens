namespace NetLens.Services.Recapture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class RecaptureCorrelationService
{
    private async ValueTask<RecaptureLink?> CompleteMatchAsync(
        RecaptureExpectation expectation,
        RecaptureMatch match,
        Exchange? exchange,
        CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var target = match.Target;
        var link = new RecaptureLink(
            0,
            expectation.LineageId,
            expectation.OriginPacketId,
            expectation.OriginExchangeId,
            target,
            match.Confidence,
            match.IsAmbiguous,
            match.Signals,
            match.Latency,
            false,
            now);
        var node = new LineageNode(
            0,
            expectation.LineageId,
            LineageNodeKind.Recaptured,
            ModificationStage.Correlated,
            now,
            target.PacketId,
            target.ExchangeId,
            target.FlowId,
            null,
            expectation.Plane,
            expectation.Channel,
            exchange is null ? "回抓命中" : "回抓关联（应用会话）",
            $"置信度 {match.Confidence:F2}",
            null,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["policy"] = expectation.Policy.ToString() });
        try
        {
            link = link with { Id = await _store.LinkAsync(link, ct).ConfigureAwait(false) };
            node = node with { Id = await _store.AppendNodeAsync(node, ct).ConfigureAwait(false) };
            await _store.UpdateStateAsync(expectation.LineageId, ModificationStage.Correlated, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailure("CompleteMatch", ex);
            return null;
        }

        OnMatched(expectation.Id, match.IsAmbiguous);
        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.RecaptureMatched,
            $"Recapture matched: lineage={expectation.LineageId} confidence={match.Confidence:F2} ambiguous={match.IsAmbiguous}"));
        if (match.IsAmbiguous)
        {
            _log.Write(new LogEntry(
                now,
                LogLevel.Warn,
                Category,
                LogEvents.RecaptureAmbiguous,
                $"Recapture ambiguous: lineage={expectation.LineageId}"));
        }

        if (_events is not null)
        {
            await _events.PublishAsync(new RecaptureLinkedEvent(expectation.LineageId, link, now), ct).ConfigureAwait(false);
            await _events.PublishAsync(
                new LineageUpdatedEvent(
                    expectation.LineageId,
                    new LineageUpdate(expectation.LineageId, node, link, ModificationStage.Correlated, now),
                    now),
                ct).ConfigureAwait(false);
        }

        return link;
    }

    private void OnMatched(Guid expectationId, bool ambiguous)
    {
        lock (_gate)
        {
            _totalMatched++;
            if (ambiguous)
            {
                _totalAmbiguous++;
            }
            if (_matchCounts.TryGetValue(expectationId, out var count))
            {
                count++;
            }
            else
            {
                count = 1;
            }

            var expectation = FindWatch(expectationId);
            if (expectation is not null && count >= Math.Max(1, expectation.MaxMatches))
            {
                _watches.RemoveAll(item => item.Id == expectationId);
                _matchCounts.Remove(expectationId);
            }
            else
            {
                _matchCounts[expectationId] = count;
            }
        }
    }

    private RecaptureExpectation? FindWatch(Guid expectationId)
    {
        foreach (var watch in _watches)
        {
            if (watch.Id == expectationId)
            {
                return watch;
            }
        }

        return null;
    }

    private void LogPersistFailure(string operation, Exception ex)
    {
        var error = ex is NetLensException nle
            ? nle.Error
            : new ErrorInfo(ErrorKind.Storage, "lineage.persist_failed", ex.Message);
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            Category,
            LogEvents.LineagePersistFailed,
            $"Lineage persist failed: {operation} {error.Code}"));
        _faults?.Report(new FaultEvent(
            Guid.NewGuid(),
            _clock.UtcNow,
            FaultSeverity.Recoverable,
            "recapture",
            operation,
            error,
            UserVisible: false,
            error.Message,
            Guid.Empty));
    }
}
