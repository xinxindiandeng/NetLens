namespace NetLens.Modules.Storage;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>内存轨迹存储（最小实现）：轨迹/节点/回抓边/改包记录；线程安全，重启不保证持久化。</summary>
public sealed partial class InMemoryLineageStore : ILineageStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, TrafficLineage> _lineages = new();
    private readonly List<ModificationRecord> _modifications = new();
    private readonly List<(long? SessionId, AnalysisInsight Insight)> _insights = [];
    private readonly IClock _clock;
    private long _nextNodeId;
    private long _nextLinkId;

    /// <summary>Construct in-memory lineage store.</summary>
    public InMemoryLineageStore(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Saved modification records snapshot.</summary>
    public IReadOnlyList<ModificationRecord> Modifications
    {
        get
        {
            lock (_gate)
            {
                return _modifications.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<Guid> EnsureLineageAsync(TrafficLineage seed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(seed);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var id = seed.Id == Guid.Empty ? Guid.NewGuid() : seed.Id;
            if (_lineages.ContainsKey(id))
            {
                return ValueTask.FromResult(id);
            }

            var now = _clock.UtcNow;
            var created = seed.CreatedAt == default ? now : seed.CreatedAt;
            var updated = seed.UpdatedAt == default ? created : seed.UpdatedAt;
            _lineages[id] = seed with { Id = id, CreatedAt = created, UpdatedAt = updated };
            return ValueTask.FromResult(id);
        }
    }

    /// <inheritdoc />
    public ValueTask<long> AppendNodeAsync(LineageNode node, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(node);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_lineages.TryGetValue(node.LineageId, out var lineage))
            {
                throw NotFound("lineage.not_found", "Lineage not found.");
            }

            var id = ++_nextNodeId;
            var nodes = new List<LineageNode>(lineage.Nodes) { node with { Id = id } };
            _lineages[lineage.Id] = lineage with { Nodes = nodes, UpdatedAt = _clock.UtcNow };
            return ValueTask.FromResult(id);
        }
    }

    /// <inheritdoc />
    public ValueTask<long> LinkAsync(RecaptureLink link, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(link);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_lineages.TryGetValue(link.LineageId, out var lineage))
            {
                throw NotFound("lineage.not_found", "Lineage not found.");
            }

            var id = ++_nextLinkId;
            var links = new List<RecaptureLink>(lineage.Links) { link with { Id = id } };
            _lineages[lineage.Id] = lineage with { Links = links, UpdatedAt = _clock.UtcNow };
            return ValueTask.FromResult(id);
        }
    }

    private static NetLensException NotFound(string code, string message) =>
        new(new ErrorInfo(ErrorKind.NotFound, code, message));
}
