namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureSenderEchoTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CorrelatePacket_SenderEcho_MatchesTransportPayloadAgainstEmittedFrame()
    {
        var ct = TestContext.Current.CancellationToken;
        var emitted = Emitted(66);
        var frame = UdpFrame(emitted);
        var clock = new FakeClock(Start);
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, new TypedEventBus(), clock, new CollectingLogSink());
        var sessionId = await ModificationTestData.AddPacketAsync(sessions, clock, 1, frame, timestamp: Start);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: sessionId, rootPacketId: 1, now: Start), ct);
        var expectation = ModificationTestData.Expectation(
            lineageId,
            sessionId,
            Start,
            RecaptureTarget.ModifiedPacket,
            PayloadFingerprint.Compute(emitted, 256),
            emitted.Length,
            flowKey: null,
            direction: PacketDirection.Outbound,
            policy: RecaptureMatchPolicy.SenderEcho,
            channel: ModificationChannel.SenderInject,
            originPacketId: 1);
        await correlator.ArmWatchAsync(expectation, ct);

        var link = await correlator.TryCorrelateAsync(1, ct);

        Assert.NotNull(link);
        Assert.Equal(1d, link!.Confidence, 6);
        Assert.Equal(1, link.ReCaptured.PacketId);
        Assert.Equal(lineageId, link.LineageId);
        Assert.Equal(ModificationStage.Correlated, (await store.GetAsync(lineageId, ct))!.State);
        Assert.Empty(correlator.ActiveWatches);
    }

    [Fact]
    public async Task CorrelatePacket_SenderEcho_RejectsWirePacketWithDifferentPayloadLength()
    {
        var ct = TestContext.Current.CancellationToken;
        var emitted = Emitted(66);
        var frame = UdpFrame(Emitted(10));
        var clock = new FakeClock(Start);
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, new TypedEventBus(), clock, new CollectingLogSink());
        var sessionId = await ModificationTestData.AddPacketAsync(sessions, clock, 1, frame, timestamp: Start);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(ModificationTestData.Seed(lineageId, sessionId: sessionId, rootPacketId: 1, now: Start), ct);
        var expectation = ModificationTestData.Expectation(
            lineageId,
            sessionId,
            Start,
            RecaptureTarget.ModifiedPacket,
            PayloadFingerprint.Compute(emitted, 256),
            emitted.Length,
            flowKey: null,
            direction: PacketDirection.Outbound,
            policy: RecaptureMatchPolicy.SenderEcho,
            channel: ModificationChannel.SenderInject,
            originPacketId: 1);
        await correlator.ArmWatchAsync(expectation, ct);

        Assert.Null(await correlator.TryCorrelateAsync(1, ct));
        Assert.Single(correlator.ActiveWatches);
    }

    private static byte[] Emitted(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)((i * 7) + 3);
        }

        return bytes;
    }

    /// <summary>构造以太网 + IPv4 + UDP 帧，载荷为 <paramref name="payload"/>。</summary>
    private static byte[] UdpFrame(byte[] payload)
    {
        var frame = new byte[14 + 20 + 8 + payload.Length];
        frame[12] = 0x08;
        frame[13] = 0x00;
        frame[14] = 0x45;
        var total = 20 + 8 + payload.Length;
        frame[16] = (byte)(total >> 8);
        frame[17] = (byte)total;
        frame[22] = 64;
        frame[23] = 17;
        frame[26] = 192;
        frame[27] = 168;
        frame[28] = 0;
        frame[29] = 10;
        frame[30] = 192;
        frame[31] = 168;
        frame[32] = 0;
        frame[33] = 1;
        var udpLength = 8 + payload.Length;
        frame[38] = (byte)(udpLength >> 8);
        frame[39] = (byte)udpLength;
        payload.CopyTo(frame, 42);
        return frame;
    }
}
