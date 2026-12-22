namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Modules.Storage;
using NetLens.Services.Lineage;
using Xunit;

public sealed class LineageServiceQueryTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task QueryAndFind_ReturnsAndFiltersLineages()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        var store = new InMemoryLineageStore(clock);
        var lineageA = Guid.NewGuid();
        var lineageB = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageA, sessionId: 7, rootPacketId: 11, rootExchangeId: 21, now: Start), ct);
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageB, sessionId: 8, rootPacketId: 12, now: Start.AddSeconds(10)), ct);
        var nodeId = await store.AppendNodeAsync(
            ModificationTestData.Node(lineageA, LineageNodeKind.Original, ModificationStage.Planned, Start, packetId: 13),
            ct);
        Assert.True(nodeId > 0);

        using var service = new LineageService(store, events: null, clock, log);
        Assert.NotNull(await service.GetAsync(lineageA, ct));
        Assert.Null(await service.GetAsync(Guid.NewGuid(), ct));

        var invalidPacket = await Assert.ThrowsAsync<NetLensException>(() => service.FindByPacketAsync(0, ct).AsTask());
        Assert.Equal("lineage.invalid_packet", invalidPacket.Code);
        var invalidExchange = await Assert.ThrowsAsync<NetLensException>(() => service.FindByExchangeAsync(0, ct).AsTask());
        Assert.Equal("lineage.invalid_exchange", invalidExchange.Code);

        Assert.Equal(lineageA, (await service.FindByPacketAsync(11, ct))!.Id);
        Assert.Equal(lineageA, (await service.FindByPacketAsync(13, ct))!.Id);
        Assert.Null(await service.FindByPacketAsync(999, ct));
        Assert.Equal(lineageA, (await service.FindByExchangeAsync(21, ct))!.Id);
        Assert.Null(await service.FindByExchangeAsync(999, ct));

        var all = await service.QueryAsync(new LineageQuery(), ct);
        Assert.Equal(2, all.Count);
        Assert.Equal(2, (await service.QueryAsync(new LineageQuery(State: ModificationStage.Planned), ct)).Count);
        Assert.Empty(await service.QueryAsync(new LineageQuery(State: ModificationStage.Verified), ct));
        Assert.Equal(lineageA, Assert.Single(await service.QueryAsync(new LineageQuery(SessionId: 7), ct)).Id);
        Assert.Equal(lineageB, Assert.Single(await service.QueryAsync(new LineageQuery(SessionId: 8), ct)).Id);
        Assert.Equal(lineageA, Assert.Single(await service.QueryAsync(new LineageQuery(PacketId: 13), ct)).Id);
        Assert.Equal(lineageA, Assert.Single(await service.QueryAsync(new LineageQuery(ExchangeId: 21), ct)).Id);
        Assert.Equal(lineageA, Assert.Single(await service.QueryAsync(new LineageQuery(Plane: MutationPlane.RawPacket), ct)).Id);
        Assert.Empty(await service.QueryAsync(new LineageQuery(Plane: MutationPlane.Application), ct));
        Assert.Equal(lineageB, Assert.Single(await service.QueryAsync(new LineageQuery(Limit: 1), ct)).Id);
    }

    [Fact]
    public async Task Watch_ReceivesLineageUpdatedEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        var store = new InMemoryLineageStore(clock);
        var bus = new TypedEventBus();
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, now: Start), ct);
        using var service = new LineageService(store, bus, clock, log);
        using var watchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchTask = Task.Run(
            async () =>
            {
                await foreach (var update in service.WatchAsync(lineageId, watchCts.Token))
                {
                    return update;
                }

                return null;
            },
            ct);

        var expected = new LineageUpdate(
            lineageId,
            ModificationTestData.Node(lineageId, LineageNodeKind.Modified, ModificationStage.Applied, Start.AddSeconds(5)),
            null,
            ModificationStage.Applied,
            Start.AddSeconds(5));
        for (var attempt = 0; attempt < 100 && !watchTask.IsCompleted; attempt++)
        {
            await bus.PublishAsync(new LineageUpdatedEvent(lineageId, expected, Start.AddSeconds(5)), ct);
            if (!watchTask.IsCompleted)
            {
                await Task.Delay(10, ct);
            }
        }

        var received = await watchTask.WaitAsync(TimeSpan.FromSeconds(2), ct);
        Assert.NotNull(received);
        Assert.Equal(lineageId, received!.LineageId);
        Assert.Equal(ModificationStage.Applied, received.State);
        Assert.Equal(expected.Node, received.Node);
    }
}
