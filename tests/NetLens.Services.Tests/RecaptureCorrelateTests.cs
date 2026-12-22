namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureCorrelateTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CorrelatePacket_MatchesWritesLineagePublishesEventsAndAutoDisarms()
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("recapture-payload-0123456789");
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var bus = new TypedEventBus();
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, bus, clock, log);
        var sessionId = await ModificationTestData.AddPacketAsync(sessions, clock, 1, payload, timestamp: Start);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: sessionId, rootPacketId: 1, now: Start), ct);
        var fp = PayloadFingerprint.Compute(payload, 256);

        RecaptureLinkedEvent? linked = null;
        LineageUpdatedEvent? updated = null;
        using var sub1 = bus.Subscribe<RecaptureLinkedEvent>((evt, _) =>
        {
            linked = evt;
            return ValueTask.CompletedTask;
        });
        using var sub2 = bus.Subscribe<LineageUpdatedEvent>((evt, _) =>
        {
            updated = evt;
            return ValueTask.CompletedTask;
        });

        var expectation = ModificationTestData.Expectation(
            lineageId,
            sessionId,
            Start,
            RecaptureTarget.ModifiedPacket,
            fp,
            payload.Length,
            flowKey: ModificationTestData.Flow(),
            direction: PacketDirection.Outbound,
            originPacketId: 1);
        await correlator.ArmWatchAsync(expectation, ct);

        var invalid = await Assert.ThrowsAsync<NetLensException>(() => correlator.TryCorrelateAsync(0, ct).AsTask());
        Assert.Equal("recapture.invalid_packet", invalid.Code);
        Assert.Null(await correlator.TryCorrelateAsync(999, ct));

        var link = await correlator.TryCorrelateAsync(1, ct);

        Assert.NotNull(link);
        Assert.True(link!.Id > 0);
        Assert.Equal(1d, link.Confidence, 6);
        Assert.Equal(1, link.ReCaptured.PacketId);
        Assert.Equal(lineageId, link.LineageId);
        var stored = await store.GetAsync(lineageId, ct);
        Assert.NotNull(stored);
        Assert.Equal(ModificationStage.Correlated, stored!.State);
        var savedLink = Assert.Single(stored.Links);
        Assert.Equal(link.Id, savedLink.Id);
        var node = Assert.Single(stored.Nodes);
        Assert.Equal(LineageNodeKind.Recaptured, node.Kind);
        Assert.Equal(ModificationStage.Correlated, node.Stage);
        Assert.Equal(1, node.PacketId);

        Assert.NotNull(linked);
        Assert.Equal(lineageId, linked!.LineageId);
        Assert.NotNull(updated);
        Assert.Equal(ModificationStage.Correlated, updated!.Update.State);
        Assert.True(log.HasEvent(LogEvents.RecaptureMatched));
        Assert.Empty(correlator.ActiveWatches);
        Assert.Equal(1, correlator.Metrics.TotalMatched);
        Assert.Null(await correlator.TryCorrelateAsync(1, ct));
    }
}
