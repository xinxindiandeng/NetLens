namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

internal sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset start) => UtcNow = start;

    public DateTimeOffset UtcNow { get; set; }

    public long TimestampNanos => UtcNow.ToUnixTimeSeconds() * 1_000_000_000L;

    public void Advance(TimeSpan delta) => UtcNow += delta;
}

internal sealed class CollectingLogSink : ILogSink
{
    private readonly object _gate = new();
    private readonly List<LogEntry> _entries = [];

    public LogLevel MinLevel => LogLevel.Trace;

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public bool HasEvent(string eventId)
    {
        lock (_gate)
        {
            return _entries.Exists(entry => entry.EventId == eventId);
        }
    }

    public void Write(in LogEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public void Flush()
    {
    }
}

internal sealed class ThrowingLineageStore : ILineageStore
{
    private readonly ILineageStore _inner;

    public ThrowingLineageStore(ILineageStore inner) => _inner = inner;

    public bool FailLink { get; init; }

    public bool FailVerifyLink { get; init; }

    public bool FailAppendNode { get; init; }

    public ValueTask<Guid> EnsureLineageAsync(TrafficLineage seed, CancellationToken ct) => _inner.EnsureLineageAsync(seed, ct);

    public ValueTask<long> AppendNodeAsync(LineageNode node, CancellationToken ct)
    {
        if (FailAppendNode)
        {
            throw Failure();
        }

        return _inner.AppendNodeAsync(node, ct);
    }

    public ValueTask<long> LinkAsync(RecaptureLink link, CancellationToken ct)
    {
        if (FailLink)
        {
            throw Failure();
        }

        return _inner.LinkAsync(link, ct);
    }

    public ValueTask VerifyLinkAsync(long linkId, bool isVerified, CancellationToken ct)
    {
        if (FailVerifyLink)
        {
            throw Failure();
        }

        return _inner.VerifyLinkAsync(linkId, isVerified, ct);
    }

    public ValueTask UpdateStateAsync(Guid lineageId, ModificationStage state, CancellationToken ct) => _inner.UpdateStateAsync(lineageId, state, ct);

    public ValueTask<TrafficLineage?> GetAsync(Guid lineageId, CancellationToken ct) => _inner.GetAsync(lineageId, ct);

    public ValueTask<TrafficLineage?> FindByPacketAsync(long packetId, CancellationToken ct) => _inner.FindByPacketAsync(packetId, ct);

    public ValueTask<TrafficLineage?> FindByExchangeAsync(long exchangeId, CancellationToken ct) => _inner.FindByExchangeAsync(exchangeId, ct);

    public ValueTask<IReadOnlyList<TrafficLineage>> QueryAsync(LineageQuery query, CancellationToken ct) => _inner.QueryAsync(query, ct);

    public ValueTask SaveModificationAsync(ModificationRecord record, CancellationToken ct) => _inner.SaveModificationAsync(record, ct);

    public ValueTask SaveInsightsAsync(long? sessionId, IReadOnlyList<AnalysisInsight> insights, CancellationToken ct) =>
        _inner.SaveInsightsAsync(sessionId, insights, ct);

    public ValueTask<IReadOnlyList<AnalysisInsight>> LoadInsightsAsync(long? sessionId, int limit, CancellationToken ct) =>
        _inner.LoadInsightsAsync(sessionId, limit, ct);

    private static NetLensException Failure() =>
        new(new ErrorInfo(ErrorKind.Storage, "lineage.persist_failed", "Simulated lineage persist failure."));
}

internal static class ModificationTestData
{
    public static FlowKey Flow() => new(
        ProtocolId.Tcp,
        IPAddress.Parse("10.0.0.1"),
        12345,
        IPAddress.Parse("10.0.0.2"),
        80);

    public static async Task<long> AddPacketAsync(
        ISessionStore store,
        FakeClock clock,
        long packetId,
        byte[] payload,
        PacketDirection direction = PacketDirection.Outbound,
        FlowKey? flowKey = null,
        long? sessionId = null,
        CaptureMode mode = CaptureMode.FileImport,
        DateTimeOffset? timestamp = null)
    {
        var sid = sessionId ?? await store.CreateSessionAsync("mod-demo", mode, CaptureSourceKind.File, null, TestContext.Current.CancellationToken);
        var at = timestamp ?? clock.UtcNow;
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: at, SourceKind: CaptureSourceKind.File, Direction: direction);
        var pool = new PacketBufferPool();
        var buffer = pool.Rent(payload, meta);
        var record = new PacketRecord
        {
            Id = packetId,
            Sequence = packetId,
            Buffer = buffer,
            FlowKey = flowKey ?? Flow(),
            FlowId = 100,
            Timestamp = at,
            CapturedLength = buffer.CapturedLength,
            OriginalLength = buffer.OriginalLength,
            LinkType = 1,
            SourceKind = CaptureSourceKind.File,
            Direction = direction,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Http1,
            Verdict = PacketVerdict.Pass,
        };
        await store.AppendPacketsAsync(sid, [record], TestContext.Current.CancellationToken);
        return sid;
    }

    public static TrafficLineage Seed(
        Guid id,
        long sessionId = 7,
        long? rootPacketId = null,
        long? rootExchangeId = null,
        ModificationPlan? plan = null,
        IReadOnlyList<LineageNode>? nodes = null,
        IReadOnlyList<RecaptureLink>? links = null,
        ModificationStage state = ModificationStage.Planned,
        DateTimeOffset now = default)
    {
        var at = now == default ? new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero) : now;
        return new TrafficLineage(
            id,
            sessionId,
            "test-lineage",
            rootPacketId,
            rootExchangeId,
            state,
            nodes ?? [],
            links ?? [],
            plan,
            [],
            at,
            at);
    }

    public static LineageNode Node(
        Guid lineageId,
        LineageNodeKind kind,
        ModificationStage stage,
        DateTimeOffset at,
        long? packetId = null,
        long? exchangeId = null,
        MutationPlane plane = MutationPlane.RawPacket,
        ModificationChannel? channel = null) =>
        new(
            0,
            lineageId,
            kind,
            stage,
            at,
            packetId,
            exchangeId,
            null,
            null,
            plane,
            channel,
            kind.ToString(),
            "test-node",
            null);

    public static RecaptureExpectation Expectation(
        Guid lineageId,
        long sessionId,
        DateTimeOffset now,
        RecaptureTarget target,
        PayloadFingerprint? expectedFingerprint,
        int expectedLength,
        FlowKey? flowKey = null,
        PacketDirection? direction = null,
        RecaptureMatchPolicy policy = RecaptureMatchPolicy.StrictFingerprint,
        DateTimeOffset? expiresAt = null,
        long? originPacketId = null,
        long? originExchangeId = null,
        MutationPlane plane = MutationPlane.RawPacket,
        ModificationChannel channel = ModificationChannel.RawInterceptModify,
        string? token = null,
        double minConfidence = 0.62,
        int maxMatches = 1,
        Guid id = default) =>
        new(
            id,
            lineageId,
            sessionId,
            plane,
            channel,
            target,
            originPacketId,
            originExchangeId,
            flowKey,
            direction,
            expectedFingerprint,
            null,
            expectedLength,
            0.05,
            now,
            expiresAt ?? now.AddSeconds(30),
            policy,
            token,
            minConfidence,
            maxMatches);

    public static Exchange RequestExchange(long exchangeId, DateTimeOffset at, byte[] body, long flowId = 7)
    {
        var headers = new HttpHeaders();
        headers.Set("Content-Type", "application/json");
        var request = new HttpRequestData(
            "POST",
            "http",
            "example.test",
            "/api/items",
            string.Empty,
            "HTTP/1.1",
            headers,
            new BodyPayload(body),
            at);
        return new Exchange
        {
            Id = exchangeId,
            FlowId = flowId,
            Protocol = "http/1.1",
            Request = request,
            Timing = new ExchangeTiming(at),
        };
    }
}
