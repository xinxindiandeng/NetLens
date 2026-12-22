namespace NetLens.Services.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ModificationServiceInvalidTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task InvalidPlan_FailsWithStageEventAndLogAndWindowIsValidated()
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
            Ops: [new MutationOp(MutationKind.Replace, 99, DeleteLength: 1, Data: [0x01])]);
        var plan = await fixture.Service.PlanAsync(request, ct);
        Assert.NotNull(plan.LineageId);

        var validation = await fixture.Service.ValidateAsync(plan, ct);

        Assert.False(validation.IsValid);
        Assert.Equal("MOD.OFFSET_OUT_OF_RANGE", validation.FailureCode);
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationValidationFailed));

        ModificationStageChangedEvent? stage = null;
        fixture.Service.ModificationStageChanged += evt => stage = evt;
        var result = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(ArmRecapture: true), ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("mod.validation_failed", result.Error.Code);
        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Failed, lineage!.State);
        Assert.Equal(LineageNodeKind.Failed, lineage.Nodes[^1].Kind);
        Assert.NotNull(stage);
        Assert.Equal(ModificationStage.Failed, stage!.Stage);
        Assert.Equal("mod.validation_failed", stage.Error!.Code);

        var badWindow = await Assert.ThrowsAsync<NetLensException>(
            () => fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(RecaptureWindow: TimeSpan.FromSeconds(1)), ct));
        Assert.Equal("mod.invalid_recapture_window", badWindow.Code);
    }
}
