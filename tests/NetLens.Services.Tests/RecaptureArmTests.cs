namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureArmTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ArmWatch_ValidatesLimitsAndDisarm()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var correlator = new RecaptureCorrelationService(
            new RecaptureMatcher(),
            store,
            sessions,
            new TypedEventBus(),
            clock,
            log,
            faults: null,
            maxActiveWatches: 2);
        var lineageA = Guid.NewGuid();
        var lineageB = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageA, now: Start), ct);
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageB, now: Start), ct);
        var fp = PayloadFingerprint.Compute([1, 2, 3], 256);

        var invalid = ModificationTestData.Expectation(lineageA, 7, Start, RecaptureTarget.ModifiedPacket, fp, -1);
        var invalidError = await Assert.ThrowsAsync<NetLensException>(async () => await correlator.ArmWatchAsync(invalid, ct));
        Assert.Equal("recapture.invalid_expectation", invalidError.Code);

        var alreadyExpired = ModificationTestData.Expectation(
            lineageA,
            7,
            Start,
            RecaptureTarget.ModifiedPacket,
            fp,
            3,
            expiresAt: Start.AddSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(20));
        var expiredError = await Assert.ThrowsAsync<NetLensException>(async () => await correlator.ArmWatchAsync(alreadyExpired, ct));
        Assert.Equal("recapture.invalid_expectation", expiredError.Code);
        clock.UtcNow = Start;

        var expA = ModificationTestData.Expectation(lineageA, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3);
        var idA = await correlator.ArmWatchAsync(expA, ct);
        Assert.NotEqual(Guid.Empty, idA);
        Assert.Single(correlator.ActiveWatches);
        Assert.True(log.HasEvent(LogEvents.LineageWatchArmed));

        var expB = ModificationTestData.Expectation(lineageB, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3);
        var idB = await correlator.ArmWatchAsync(expB, ct);
        Assert.NotEqual(Guid.Empty, idB);
        Assert.Equal(2, correlator.Metrics.Active);
        Assert.Equal(2, correlator.Metrics.TotalArmed);

        var third = ModificationTestData.Expectation(lineageA, 7, Start, RecaptureTarget.ModifiedPacket, fp, 3);
        var limitError = await Assert.ThrowsAsync<NetLensException>(async () => await correlator.ArmWatchAsync(third, ct));
        Assert.Equal(ErrorKind.Validation, limitError.Error.Kind);
        Assert.Equal("recapture.watch_limit", limitError.Code);
        Assert.Equal(1, correlator.Metrics.TotalRejected);
        Assert.True(log.HasEvent(LogEvents.RecaptureAmbiguous));

        correlator.Disarm(idA);
        Assert.Single(correlator.ActiveWatches);
        var idThird = await correlator.ArmWatchAsync(third, ct);
        Assert.NotEqual(Guid.Empty, idThird);

        Assert.Equal(1, correlator.DisarmLineage(lineageA));
        Assert.Single(correlator.ActiveWatches);
        Assert.Equal(idB, correlator.ActiveWatches[0].Id);
        Assert.Equal(0, correlator.DisarmLineage(Guid.NewGuid()));
    }
}
