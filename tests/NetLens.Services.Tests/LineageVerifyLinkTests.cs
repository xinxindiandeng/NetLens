namespace NetLens.Services.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Storage;
using NetLens.Services.Lineage;
using Xunit;

public sealed class LineageVerifyLinkTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Verify_LinkConfidenceMapsVerdictsAndMarksLinkVerified()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        var store = new InMemoryLineageStore(clock);
        using var service = new LineageService(store, events: null, clock, log);
        (double Confidence, RecaptureVerdict Expected)[] cases =
        [
            (0.96, RecaptureVerdict.AppliedAsIntended),
            (0.80, RecaptureVerdict.PartiallyApplied),
            (0.50, RecaptureVerdict.Unrelated),
        ];

        foreach (var (confidence, expected) in cases)
        {
            var lineageId = Guid.NewGuid();
            await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: 7, now: Start), ct);
            var linkId = await store.LinkAsync(Link(lineageId, confidence), ct);
            Assert.True(linkId > 0);

            var result = await service.VerifyAsync(lineageId, ct);

            Assert.Equal(expected, result.Verdict);
            Assert.Equal(confidence, result.ByteSimilarity, 6);
            Assert.Contains($"link:{linkId}", result.EvidenceIds);
            var stored = await store.GetAsync(lineageId, ct);
            Assert.NotNull(stored);
            Assert.Equal(ModificationStage.Verified, stored!.State);
            var savedLink = Assert.Single(stored.Links);
            Assert.True(savedLink.IsVerified);
            var node = Assert.Single(stored.Nodes);
            Assert.Equal(LineageNodeKind.Verified, node.Kind);
            Assert.Equal(ModificationStage.Verified, node.Stage);
        }

        Assert.True(log.HasEvent(LogEvents.RecaptureVerified));
    }

    [Fact]
    public async Task Verify_PersistFailureStillReturnsVerdictAndLogsFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        var inner = new InMemoryLineageStore(clock);
        var throwing = new ThrowingLineageStore(inner) { FailVerifyLink = true };
        var lineageId = Guid.NewGuid();
        await inner.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: 7, now: Start), ct);
        await inner.LinkAsync(Link(lineageId, 0.97), ct);
        using var service = new LineageService(throwing, events: null, clock, log);

        var result = await service.VerifyAsync(lineageId, ct);

        Assert.Equal(RecaptureVerdict.AppliedAsIntended, result.Verdict);
        Assert.True(log.HasEvent(LogEvents.LineagePersistFailed));
        var stored = await inner.GetAsync(lineageId, ct);
        Assert.NotNull(stored);
        Assert.Equal(ModificationStage.Verified, stored!.State);
        Assert.False(Assert.Single(stored.Links).IsVerified);
    }

    private static RecaptureLink Link(Guid lineageId, double confidence) =>
        new(
            0,
            lineageId,
            1,
            null,
            new ReCapturedRef(RecaptureTarget.ModifiedPacket, 2, null, null),
            confidence,
            false,
            [],
            TimeSpan.Zero,
            false,
            Start.AddSeconds(1));
}
