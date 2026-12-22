namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureFailureTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CorrelatePacket_PersistFailureReturnsNullAndKeepsWatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("persist-failure-payload-0123456789");
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        using var sessions = new InMemorySessionStore(clock);
        var store = new ThrowingLineageStore(new InMemoryLineageStore(clock)) { FailLink = true };
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, events: null, clock, log);
        var sessionId = await ModificationTestData.AddPacketAsync(sessions, clock, 1, payload, timestamp: Start);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: sessionId, rootPacketId: 1, now: Start), ct);
        var fp = PayloadFingerprint.Compute(payload, 256);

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

        var link = await correlator.TryCorrelateAsync(1, ct);

        Assert.Null(link);
        Assert.True(log.HasEvent(LogEvents.LineagePersistFailed));
        Assert.Single(correlator.ActiveWatches);
        Assert.Equal(0, correlator.Metrics.TotalMatched);
    }
}
