namespace NetLens.Services.Tests;

using System.Net;
using System.Text;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

public sealed class RecaptureMatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("hello-mutation-payload-0123456789");

    [Fact]
    public void Options_DefaultsAndCustomLatency()
    {
        var defaults = new RecaptureMatchOptions();
        Assert.Equal(0.62, defaults.MinConfidence);
        Assert.Equal(0.08, defaults.AmbiguityDelta);
        Assert.Equal(8, defaults.MaxCandidatesPerExpectation);
        Assert.Equal(TimeSpan.FromSeconds(30), defaults.EffectiveMaxLatency);

        var custom = new RecaptureMatchOptions(MaxLatency: TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(5), custom.EffectiveMaxLatency);
    }

    [Fact]
    public void Score_AllMatchingSignalsProducesFullConfidence()
    {
        var fp = PayloadFingerprint.Compute(Payload, 256);
        var expectation = ModificationTestData.Expectation(
            Guid.NewGuid(),
            7,
            Now,
            RecaptureTarget.ModifiedPacket,
            fp,
            Payload.Length,
            flowKey: ModificationTestData.Flow(),
            direction: PacketDirection.Outbound,
            originPacketId: 1);
        var candidate = Candidate(1, Now, fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);

        var score = new RecaptureMatcher().Score(expectation, candidate, out var signals);

        Assert.Equal(1d, score, 6);
        Assert.Contains(signals, signal => signal.Kind == RecaptureSignalKind.Fingerprint);
        Assert.Contains(signals, signal => signal.Kind == RecaptureSignalKind.FlowMatch);
        Assert.Contains(signals, signal => signal.Kind == RecaptureSignalKind.DirectionMatch);
        Assert.Contains(signals, signal => signal.Kind == RecaptureSignalKind.LengthMatch);
        Assert.Contains(signals, signal => signal.Kind == RecaptureSignalKind.TimeProximity);
    }

    [Fact]
    public void Match_ReturnsNullBelowThreshold_AndSelectsTopNonAmbiguous()
    {
        var matcher = new RecaptureMatcher();
        var fp = PayloadFingerprint.Compute(Payload, 256);
        var expectation = ModificationTestData.Expectation(
            Guid.NewGuid(),
            7,
            Now,
            RecaptureTarget.ModifiedPacket,
            fp,
            Payload.Length,
            flowKey: ModificationTestData.Flow(),
            direction: PacketDirection.Outbound,
            originPacketId: 1);

        var differentPayload = new byte[Payload.Length];
        Array.Fill(differentPayload, (byte)0x5A);
        var weak = new RecaptureCandidate(
            3,
            null,
            100,
            new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.9.9.9"), 5555, IPAddress.Parse("10.0.0.2"), 80),
            PacketDirection.Inbound,
            Now,
            Payload.Length,
            PayloadFingerprint.Compute(differentPayload, 256));
        Assert.Null(matcher.Match(expectation, [weak]));

        var top = Candidate(1, Now, fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);
        var otherFlow = Candidate(
            2,
            Now,
            fp,
            new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.9.9.9"), 5555, IPAddress.Parse("10.0.0.2"), 80),
            PacketDirection.Outbound,
            Payload.Length);
        var match = matcher.Match(expectation, [otherFlow, top]);

        Assert.NotNull(match);
        Assert.False(match!.IsAmbiguous);
        Assert.Equal(1, match.Target.PacketId);
        Assert.Equal(RecaptureTarget.ModifiedPacket, match.Target.Kind);
        Assert.Equal(1d, match.Confidence, 6);
        Assert.Equal(TimeSpan.Zero, match.Latency);
    }

    [Fact]
    public void Match_MarksAmbiguousWhenTopTwoClose()
    {
        var fp = PayloadFingerprint.Compute(Payload, 256);
        var expectation = ModificationTestData.Expectation(
            Guid.NewGuid(),
            7,
            Now,
            RecaptureTarget.ModifiedPacket,
            fp,
            Payload.Length,
            flowKey: ModificationTestData.Flow(),
            direction: PacketDirection.Outbound,
            originPacketId: 1);
        var first = Candidate(1, Now, fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);
        var second = Candidate(2, Now.AddMilliseconds(200), fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);

        var match = new RecaptureMatcher().Match(expectation, [second, first]);

        Assert.NotNull(match);
        Assert.True(match!.IsAmbiguous);
        Assert.Equal(1, match.Target.PacketId);
    }

    [Fact]
    public void TokenFirst_UsesTokenSignalAndThreshold()
    {
        var matcher = new RecaptureMatcher();
        var fp = PayloadFingerprint.Compute(Payload, 256);
        var expectation = ModificationTestData.Expectation(
            Guid.NewGuid(),
            7,
            Now,
            RecaptureTarget.ProxyExchange,
            fp,
            Payload.Length,
            originExchangeId: 42,
            plane: MutationPlane.Application,
            channel: ModificationChannel.ProxyRewrite,
            policy: RecaptureMatchPolicy.TokenFirst,
            token: "tok-1",
            minConfidence: 0.95);
        var matched = new RecaptureCandidate(null, 42, 7, null, PacketDirection.Outbound, Now, Payload.Length, fp, "tok-1");
        var mismatched = new RecaptureCandidate(null, 42, 7, null, PacketDirection.Outbound, Now, Payload.Length, fp, "tok-2");

        var goodScore = matcher.Score(expectation, matched, out var goodSignals);
        var badScore = matcher.Score(expectation, mismatched, out var badSignals);

        Assert.Equal(1d, goodScore, 6);
        Assert.Equal(RecaptureSignalKind.Token, goodSignals[0].Kind);
        Assert.Equal(1d, goodSignals[0].Score);
        Assert.Equal(0d, badSignals[0].Score);
        Assert.True(goodScore > badScore);
        Assert.NotNull(matcher.Match(expectation, [matched]));
        Assert.Null(matcher.Match(expectation, [mismatched]));
    }

    [Fact]
    public void TimeOutsideWindow_OmitsTimeSignal_AndInsideWindowDecays()
    {
        var matcher = new RecaptureMatcher();
        var fp = PayloadFingerprint.Compute(Payload, 256);
        var expectation = ModificationTestData.Expectation(
            Guid.NewGuid(),
            7,
            Now,
            RecaptureTarget.ModifiedPacket,
            fp,
            Payload.Length,
            flowKey: ModificationTestData.Flow(),
            direction: PacketDirection.Outbound,
            originPacketId: 1);

        var expiredCandidate = Candidate(1, Now.AddSeconds(30), fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);
        matcher.Score(expectation, expiredCandidate, out var expiredSignals);
        Assert.DoesNotContain(expiredSignals, signal => signal.Kind == RecaptureSignalKind.TimeProximity);

        var midway = Candidate(1, Now.AddSeconds(15), fp, ModificationTestData.Flow(), PacketDirection.Outbound, Payload.Length);
        matcher.Score(expectation, midway, out var midwaySignals);
        var time = Assert.Single(midwaySignals, signal => signal.Kind == RecaptureSignalKind.TimeProximity);
        Assert.Equal(0.5, time.Score, 6);
    }

    private static RecaptureCandidate Candidate(
        long packetId,
        DateTimeOffset at,
        PayloadFingerprint fingerprint,
        FlowKey flowKey,
        PacketDirection direction,
        int length) =>
        new(packetId, null, 100, flowKey, direction, at, length, fingerprint);
}
