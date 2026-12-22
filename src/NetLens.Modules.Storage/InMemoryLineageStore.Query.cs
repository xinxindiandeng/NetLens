namespace NetLens.Modules.Storage;

using NetLens.Kernel.Models;

public sealed partial class InMemoryLineageStore
{
    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TrafficLineage>> QueryAsync(LineageQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        var limit = query.Limit <= 0 ? 100 : query.Limit;
        lock (_gate)
        {
            var result = new List<TrafficLineage>();
            foreach (var lineage in _lineages.Values)
            {
                if (Matches(lineage, query))
                {
                    result.Add(lineage);
                }
            }

            result.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
            if (result.Count > limit)
            {
                result.RemoveRange(limit, result.Count - limit);
            }

            return ValueTask.FromResult<IReadOnlyList<TrafficLineage>>(result);
        }
    }

    private static bool Matches(TrafficLineage lineage, LineageQuery query)
    {
        if (query.SessionId is { } sessionId && lineage.SessionId != sessionId)
        {
            return false;
        }

        if (query.LineageId is { } lineageId && lineage.Id != lineageId)
        {
            return false;
        }

        if (query.PacketId is { } packetId && !ContainsPacket(lineage, packetId))
        {
            return false;
        }

        if (query.ExchangeId is { } exchangeId && !ContainsExchange(lineage, exchangeId))
        {
            return false;
        }

        if (query.State is { } state && lineage.State != state)
        {
            return false;
        }

        if (query.Plane is { } plane && !MatchesPlane(lineage, plane))
        {
            return false;
        }

        if (query.From is { } from && lineage.UpdatedAt < from)
        {
            return false;
        }

        if (query.To is { } to && lineage.UpdatedAt > to)
        {
            return false;
        }

        return true;
    }

    private static bool MatchesPlane(TrafficLineage lineage, MutationPlane plane)
    {
        if (lineage.Plan is not null && lineage.Plan.Plane == plane)
        {
            return true;
        }

        foreach (var node in lineage.Nodes)
        {
            if (node.Plane == plane)
            {
                return true;
            }
        }

        return false;
    }
}
