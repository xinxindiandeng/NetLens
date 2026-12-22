namespace NetLens.Services.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Lineage;
using Xunit;

public sealed class LineageVerifyTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Verify_UnknownLineage_ThrowsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryLineageStore(new FakeClock(Start));
        using var service = new LineageService(store, events: null, clock: new FakeClock(Start));

        var error = await Assert.ThrowsAsync<NetLensException>(() => service.VerifyAsync(Guid.NewGuid(), ct));

        Assert.Equal(ErrorKind.NotFound, error.Error.Kind);
        Assert.Equal("lineage.not_found", error.Code);
    }

    [Fact]
    public async Task Verify_NoLink_ReturnsNoResponseAndIsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        var store = new InMemoryLineageStore(clock);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: 7, now: Start), ct);
        using var service = new LineageService(store, events: null, clock, log);

        var result = await service.VerifyAsync(lineageId, ct);

        Assert.Equal(RecaptureVerdict.NoResponse, result.Verdict);
        Assert.Equal(0d, result.ByteSimilarity);
        Assert.Contains($"lineage:{lineageId:N}", result.EvidenceIds);
        Assert.NotEmpty(result.Summary);
        Assert.True(log.HasEvent(LogEvents.RecaptureVerified));
        var stored = await store.GetAsync(lineageId, ct);
        Assert.NotNull(stored);
        Assert.Equal(ModificationStage.Expired, stored!.State);
        var node = Assert.Single(stored.Nodes);
        Assert.Equal(LineageNodeKind.Verified, node.Kind);
        Assert.Equal(ModificationStage.Expired, node.Stage);
        Assert.NotNull(node.Attributes);
        Assert.Equal("NoResponse", node.Attributes!["verdict"]);

        var second = await service.VerifyAsync(lineageId, ct);
        Assert.Equal(RecaptureVerdict.NoResponse, second.Verdict);
        var again = await store.GetAsync(lineageId, ct);
        Assert.Single(again!.Nodes);
        Assert.Equal(ModificationStage.Expired, again.State);
    }
}
