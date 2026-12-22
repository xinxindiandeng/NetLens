namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ModificationLineageContractTests
{
    [Fact]
    public void RecaptureExpectation_IsActiveUsesHalfOpenWindow()
    {
        var start = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var fp = PayloadFingerprint.Compute([1, 2, 3], 8);
        var expectation = new RecaptureExpectation(
            Guid.NewGuid(),
            Guid.NewGuid(),
            7,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            RecaptureTarget.ModifiedPacket,
            1,
            null,
            null,
            PacketDirection.Outbound,
            fp,
            null,
            3,
            0.05,
            start,
            start.AddSeconds(10),
            RecaptureMatchPolicy.StrictFingerprint,
            null,
            0.62,
            1);

        Assert.False(expectation.IsActive(start.AddMilliseconds(-1)));
        Assert.True(expectation.IsActive(start));
        Assert.True(expectation.IsActive(start.AddSeconds(9)));
        Assert.False(expectation.IsActive(start.AddSeconds(10)));
    }

    [Fact]
    public void ModificationAndLineageEventCodesAreRegistered()
    {
        Assert.Empty(LogEventIdRegistry.Validate());
        Assert.True(LogEventIdRegistry.TryGet(LogEvents.ModificationPlanCreated, out var mod));
        Assert.Equal("MOD", mod!.Prefix);
        Assert.True(LogEventIdRegistry.TryGet(LogEvents.RecaptureMatched, out var lin));
        Assert.Equal("LIN", lin!.Prefix);
        Assert.Equal(7, LogEventIdRegistry.ByPrefix("MOD").Count);
        Assert.Equal(7, LogEventIdRegistry.ByPrefix("LIN").Count);
        var decision = new RawInterceptDecision(RawInterceptVerdict.Modify, [1, 2]);
        Assert.Equal(RawInterceptVerdict.Modify, decision.Verdict);
    }
}
