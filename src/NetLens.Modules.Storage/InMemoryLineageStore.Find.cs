namespace NetLens.Modules.Storage;

using NetLens.Kernel.Models;

public sealed partial class InMemoryLineageStore
{
    /// <inheritdoc />
    public ValueTask<TrafficLineage?> FindByPacketAsync(long packetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            TrafficLineage? best = null;
            foreach (var lineage in _lineages.Values)
            {
                if (!ContainsPacket(lineage, packetId))
                {
                    continue;
                }

                if (best is null || lineage.UpdatedAt > best.UpdatedAt)
                {
                    best = lineage;
                }
            }

            return ValueTask.FromResult(best);
        }
    }

    /// <inheritdoc />
    public ValueTask<TrafficLineage?> FindByExchangeAsync(long exchangeId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            TrafficLineage? best = null;
            foreach (var lineage in _lineages.Values)
            {
                if (!ContainsExchange(lineage, exchangeId))
                {
                    continue;
                }

                if (best is null || lineage.UpdatedAt > best.UpdatedAt)
                {
                    best = lineage;
                }
            }

            return ValueTask.FromResult(best);
        }
    }

    private static bool ContainsPacket(TrafficLineage lineage, long packetId)
    {
        if (lineage.RootPacketId == packetId)
        {
            return true;
        }

        foreach (var node in lineage.Nodes)
        {
            if (node.PacketId == packetId)
            {
                return true;
            }
        }

        foreach (var link in lineage.Links)
        {
            if (link.OriginPacketId == packetId || link.ReCaptured.PacketId == packetId)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsExchange(TrafficLineage lineage, long exchangeId)
    {
        if (lineage.RootExchangeId == exchangeId)
        {
            return true;
        }

        foreach (var node in lineage.Nodes)
        {
            if (node.ExchangeId == exchangeId)
            {
                return true;
            }
        }

        foreach (var link in lineage.Links)
        {
            if (link.OriginExchangeId == exchangeId || link.ReCaptured.ExchangeId == exchangeId)
            {
                return true;
            }
        }

        return false;
    }
}
