namespace NetLens.Services.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using Xunit;

public sealed class ModificationServiceRawInterceptTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Execute_RawInterceptModify_ArmsRecaptureAndPersistsSuccess()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start, interceptSupported: true);
        byte[] payload = [0x10, 0x20, 0x30, 0x40];
        var sessionId = await ModificationTestData.AddPacketAsync(fixture.Sessions, fixture.Clock, 1, payload, timestamp: Start);
        var request = new ModificationPlanRequest(
            sessionId,
            1,
            null,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            Ops: [new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])]);
        var plan = await fixture.Service.PlanAsync(request, ct);

        var missing = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(ArmRecapture: false), ct);

        Assert.False(missing.IsSuccess);
        Assert.Equal(ModificationStage.Failed, missing.Stage);
        Assert.Equal("mod.intercept_missing", missing.Error!.Code);

        var pending = fixture.Controller.Enqueue(
            new PendingIntercept(Guid.Empty, 1, ModificationTestData.Flow(), PacketDirection.Outbound, payload.Length, Start));
        var options = new ModificationExecutionOptions(ArmRecapture: true, InterceptId: pending.Id);
        var result = await fixture.Service.ExecuteAsync(plan, options, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Equal(pending.Id, result.InterceptId);
        byte[] expected = [0xAA, 0x20, 0x30, 0x40];
        Assert.Equal(expected, result.EmittedFrame!.Value.ToArray());
        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Released, lineage!.State);
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Released);
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationExecuted));
        var watch = Assert.Single(fixture.Correlator.ActiveWatches);
        Assert.Equal(plan.LineageId.Value, watch.LineageId);
        Assert.Equal(sessionId, watch.SessionId);
        Assert.Equal(RecaptureTarget.ModifiedPacket, watch.Target);
        Assert.Equal(RecaptureMatchPolicy.StrictFingerprint, watch.Policy);
        Assert.Equal(payload.Length, watch.ExpectedLength);
        Assert.Equal(1, watch.OriginPacketId);

        var invalid = await Assert.ThrowsAsync<NetLensException>(
            () => fixture.Service.SubmitInterceptDecisionAsync(Guid.Empty, new RawInterceptDecision(RawInterceptVerdict.Allow), ct));
        Assert.Equal("mod.invalid_intercept", invalid.Code);
        var allow = fixture.Controller.Enqueue(
            new PendingIntercept(Guid.Empty, 2, ModificationTestData.Flow(), PacketDirection.Outbound, payload.Length, Start));
        await fixture.Service.SubmitInterceptDecisionAsync(allow.Id, new RawInterceptDecision(RawInterceptVerdict.Allow), ct);
        Assert.Empty(fixture.Controller.Pending);
        Assert.Equal(2, fixture.Controller.Decisions.Count);
        Assert.Equal(RawInterceptVerdict.Allow, fixture.Controller.Decisions[1].Decision.Verdict);
    }
}
