namespace NetLens.Services.Lineage;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

public sealed partial class LineageService
{
    private const string Category = "NetLens.Services.Lineage.LineageService";

    /// <summary>验证改包回抓结果：判定 AppliedAsIntended / PartiallyApplied / RejectedByPeer / NoResponse / Unrelated，写 Verified 节点并更新状态。</summary>
    public async Task<RecaptureVerification> VerifyAsync(Guid lineageId, CancellationToken ct = default)
    {
        var lineage = await _store.GetAsync(lineageId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "lineage.not_found", $"Lineage not found: {lineageId}."));
        var now = _clock.UtcNow;
        var latest = LatestLink(lineage);
        var verdict = RecaptureVerdict.NoResponse;
        var similarity = 0d;
        var summary = "未回抓：期望窗口内未观测到目标（抓包源不可见/被 NAT 重写/对端静默丢弃）。";
        if (latest is not null)
        {
            similarity = latest.Confidence;
            verdict = latest.Confidence >= 0.95
                ? RecaptureVerdict.AppliedAsIntended
                : latest.Confidence >= 0.7
                    ? RecaptureVerdict.PartiallyApplied
                    : RecaptureVerdict.Unrelated;
            summary = $"回抓置信度 {latest.Confidence:F2}，判定 {verdict}。";
        }

        var finalState = verdict == RecaptureVerdict.NoResponse ? ModificationStage.Expired : ModificationStage.Verified;
        var evidence = new List<string>();
        if (latest is not null)
        {
            evidence.Add($"link:{latest.Id}");
        }

        evidence.Add($"lineage:{lineageId:N}");
        if (latest is not null)
        {
            await TryPersistAsync(
                () => _store.VerifyLinkAsync(latest.Id, true, ct),
                "VerifyLink").ConfigureAwait(false);
        }

        LineageNode? written = null;
        if (!HasVerifiedNode(lineage))
        {
            var node = BuildVerifiedNode(lineage, latest, finalState, summary, now);
            written = node;
            try
            {
                var id = await _store.AppendNodeAsync(node, ct).ConfigureAwait(false);
                written = node with { Id = id };
                await _store.UpdateStateAsync(lineageId, finalState, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NetLensException or IOException)
            {
                LogPersistFailed("VerifyAsync", ex);
            }
        }
        else
        {
            await TryPersistAsync(
                () => _store.UpdateStateAsync(lineageId, finalState, ct),
                "UpdateState").ConfigureAwait(false);
        }

        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.RecaptureVerified,
            $"Recapture verified: {lineageId} verdict={verdict} similarity={similarity:F2}"));
        if (written is not null && _events is not null)
        {
            await _events.PublishAsync(
                new LineageUpdatedEvent(lineageId, new LineageUpdate(lineageId, written, latest, finalState, now), now),
                ct).ConfigureAwait(false);
        }

        return new RecaptureVerification(lineageId, verdict, similarity, [], evidence, summary, now);
    }

    private static RecaptureLink? LatestLink(TrafficLineage lineage)
    {
        RecaptureLink? latest = null;
        foreach (var link in lineage.Links)
        {
            if (latest is null || link.Id > latest.Id)
            {
                latest = link;
            }
        }

        return latest;
    }

    private static bool HasVerifiedNode(TrafficLineage lineage)
    {
        foreach (var node in lineage.Nodes)
        {
            if (node.Kind == LineageNodeKind.Verified)
            {
                return true;
            }
        }

        return false;
    }

    private static LineageNode BuildVerifiedNode(
        TrafficLineage lineage,
        RecaptureLink? link,
        ModificationStage state,
        string summary,
        DateTimeOffset now)
    {
        var plane = lineage.Plan?.Plane ?? MutationPlane.RawPacket;
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["verdict"] = state == ModificationStage.Expired ? nameof(RecaptureVerdict.NoResponse) : state.ToString(),
        };
        return new LineageNode(
            0,
            lineage.Id,
            LineageNodeKind.Verified,
            state,
            now,
            link?.ReCaptured.PacketId,
            link?.ReCaptured.ExchangeId,
            link?.ReCaptured.FlowId,
            null,
            plane,
            lineage.Plan?.Channel,
            "回抓验证",
            summary,
            lineage.Plan?.Id.ToString("N"),
            attributes);
    }

    private async Task TryPersistAsync(Func<ValueTask> action, string operation)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NetLensException or IOException)
        {
            LogPersistFailed(operation, ex);
        }
    }

    private void LogPersistFailed(string operation, Exception ex)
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
            "lineage",
            operation,
            error,
            UserVisible: false,
            error.Message,
            Guid.Empty));
    }
}
