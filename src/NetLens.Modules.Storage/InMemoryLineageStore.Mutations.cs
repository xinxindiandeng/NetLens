namespace NetLens.Modules.Storage;

using NetLens.Kernel.Models;

public sealed partial class InMemoryLineageStore
{
    /// <inheritdoc />
    public ValueTask VerifyLinkAsync(long linkId, bool isVerified, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Guid? foundId = null;
            TrafficLineage? updated = null;
            foreach (var pair in _lineages)
            {
                var lineage = pair.Value;
                for (var i = 0; i < lineage.Links.Count; i++)
                {
                    if (lineage.Links[i].Id != linkId)
                    {
                        continue;
                    }

                    var links = new List<RecaptureLink>(lineage.Links);
                    links[i] = links[i] with { IsVerified = isVerified };
                    updated = lineage with { Links = links, UpdatedAt = _clock.UtcNow };
                    foundId = lineage.Id;
                    break;
                }

                if (foundId is not null)
                {
                    break;
                }
            }

            if (foundId is null || updated is null)
            {
                throw NotFound("lineage.link_not_found", "Recapture link not found.");
            }

            _lineages[foundId.Value] = updated;
            return ValueTask.CompletedTask;
        }
    }

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(Guid lineageId, ModificationStage state, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_lineages.TryGetValue(lineageId, out var lineage))
            {
                throw NotFound("lineage.not_found", "Lineage not found.");
            }

            _lineages[lineageId] = lineage with { State = state, UpdatedAt = _clock.UtcNow };
            return ValueTask.CompletedTask;
        }
    }

    /// <inheritdoc />
    public ValueTask<TrafficLineage?> GetAsync(Guid lineageId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _lineages.TryGetValue(lineageId, out var lineage);
            return ValueTask.FromResult(lineage);
        }
    }

    /// <inheritdoc />
    public ValueTask SaveModificationAsync(ModificationRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _modifications.RemoveAll(item => item.RecordId == record.RecordId);
            _modifications.Add(record);
            return ValueTask.CompletedTask;
        }
    }

    /// <inheritdoc />
    public ValueTask SaveInsightsAsync(long? sessionId, IReadOnlyList<AnalysisInsight> insights, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(insights);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            foreach (var insight in insights)
            {
                _insights.RemoveAll(item => item.SessionId == sessionId && string.Equals(item.Insight.Id, insight.Id, StringComparison.Ordinal));
                _insights.Add((sessionId, insight));
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AnalysisInsight>> LoadInsightsAsync(long? sessionId, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<AnalysisInsight> result = _insights
                .Where(item => item.SessionId == sessionId)
                .Select(item => item.Insight)
                .Reverse()
                .Take(Math.Max(0, limit))
                .ToList();
            return ValueTask.FromResult(result);
        }
    }
}
