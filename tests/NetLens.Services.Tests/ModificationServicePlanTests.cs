namespace NetLens.Services.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using Xunit;

public sealed class ModificationServicePlanTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PlanValidateDryRunAndAbort_RecordLineageAndEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        byte[] payload = [0x10, 0x20, 0x30, 0x40];
        var sessionId = await ModificationTestData.AddPacketAsync(fixture.Sessions, fixture.Clock, 1, payload, timestamp: Start);
        var request = new ModificationPlanRequest(
            sessionId,
            1,
            null,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            Ops: [new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])],
            Notes: "test");

        var plan = await fixture.Service.PlanAsync(request, ct);

        Assert.NotNull(plan.LineageId);
        Assert.NotEqual(Guid.Empty, plan.LineageId!.Value);
        Assert.Equal(sessionId, plan.SessionId);
        Assert.Single(plan.ResolvedOps);
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationPlanCreated));
        var lineage = await fixture.Store.GetAsync(plan.LineageId.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Planned, lineage!.State);
        Assert.Equal(LineageNodeKind.Original, Assert.Single(lineage.Nodes).Kind);

        var validation = await fixture.Service.ValidateAsync(plan, ct);

        Assert.True(validation.IsValid);
        Assert.NotNull(validation.Preview);
        byte[] expected = [0xAA, 0x20, 0x30, 0x40];
        Assert.Equal(expected, validation.Preview!.FramedBytes!.Value.ToArray());
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationPreviewCompleted));

        var dry = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(DryRun: true, ArmRecapture: true), ct);

        Assert.True(dry.IsSuccess);
        Assert.Equal(ModificationStage.Validated, dry.Stage);
        Assert.Equal(expected, dry.EmittedFrame!.Value.ToArray());
        Assert.Null(dry.Send);
        Assert.Null(dry.InterceptId);
        Assert.Empty(fixture.Correlator.ActiveWatches);

        ModificationStageChangedEvent? stage = null;
        fixture.Service.ModificationStageChanged += evt => stage = evt;
        await fixture.Service.AbortAsync(plan.LineageId.Value, "cancel", ct);

        var aborted = await fixture.Store.GetAsync(plan.LineageId.Value, ct);
        Assert.NotNull(aborted);
        Assert.Equal(ModificationStage.Aborted, aborted!.State);
        Assert.Equal(2, aborted.Nodes.Count);
        var last = aborted.Nodes[1];
        Assert.Equal(LineageNodeKind.Failed, last.Kind);
        Assert.Equal(ModificationStage.Aborted, last.Stage);
        Assert.Equal("cancel", last.Summary);
        Assert.NotNull(stage);
        Assert.Equal(ModificationStage.Aborted, stage!.Stage);
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationAborted));

        var missing = await Assert.ThrowsAsync<NetLensException>(() => fixture.Service.AbortAsync(Guid.NewGuid(), null, ct));
        Assert.Equal("lineage.not_found", missing.Code);
    }
}
