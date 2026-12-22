namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureSweepTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SweepExpired_WritesExpiredNodeOncePerLineageAndPublishesEvent()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var bus = new TypedEventBus();
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, bus, clock, log);
        var lineageA = Guid.NewGuid();
        var lineageB = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageA, now: Start), ct);
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageB, now: Start), ct);
        var fp = PayloadFingerprint.Compute([1, 2, 3], 256);

        LineageUpdatedEvent? updated = null;
        using var sub = bus.Subscribe<LineageUpdatedEvent>((evt, _) =>
        {
            updated = evt;
            return ValueTask.CompletedTask;
        });

        var first = ModificationTestData.Expectation(lineageA, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3, expiresAt: Start.AddSeconds(10));
        var second = ModificationTestData.Expectation(lineageA, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3, expiresAt: Start.AddSeconds(10));
        var other = ModificationTestData.Expectation(lineageB, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3, expiresAt: Start.AddSeconds(50));
        await correlator.ArmWatchAsync(first, ct);
        await correlator.ArmWatchAsync(second, ct);
        await correlator.ArmWatchAsync(other, ct);

        clock.Advance(TimeSpan.FromSeconds(20));
        var expired = await correlator.SweepExpiredAsync(ct);

        Assert.Equal(2, expired);
        Assert.Equal(2, correlator.Metrics.TotalExpired);
        Assert.Single(correlator.ActiveWatches);
        var storedA = await store.GetAsync(lineageA, ct);
        Assert.NotNull(storedA);
        Assert.Equal(ModificationStage.Expired, storedA!.State);
        var node = Assert.Single(storedA.Nodes);
        Assert.Equal(LineageNodeKind.Expired, node.Kind);
        Assert.Equal(ModificationStage.Expired, node.Stage);
        var storedB = await store.GetAsync(lineageB, ct);
        Assert.NotNull(storedB);
        Assert.Equal(ModificationStage.Planned, storedB!.State);
        Assert.Empty(storedB.Nodes);
        Assert.NotNull(updated);
        Assert.Equal(lineageA, updated!.LineageId);
        Assert.True(log.HasEvent(LogEvents.RecaptureExpired));
        Assert.Equal(0, await correlator.SweepExpiredAsync(ct));
    }
}
