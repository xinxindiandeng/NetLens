namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// 应用平面改包（主文档 §13.3.2 / §13.5.1 / §13.5.4）：<see cref="ModificationPlan"/> 携带 <see cref="BreakpointEdit"/>、
/// 应用平面校验与预览（无字节帧）、<c>BreakpointResume</c> 通道校验暂停并带编辑放行、服务层失败回滚（原样放行）、
/// 回抓期望对应用平面不携带指纹。
/// </summary>
public sealed class ModificationAppPlaneTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Validate_ApplicationPlane_RequiresAppEditAndBuildsPreview()
    {
        var engine = new ModificationEngine(clock: new FakeClock(Start));

        var missing = engine.Validate(AppPlan(null), null);
        Assert.False(missing.IsValid);
        Assert.Equal("MOD.APP_EDIT_MISSING", missing.FailureCode);
        Assert.Null(missing.Preview);

        var empty = engine.Validate(AppPlan(new BreakpointEdit()), null);
        Assert.False(empty.IsValid);
        Assert.Equal("MOD.EMPTY_RESULT", empty.FailureCode);

        var edit = new BreakpointEdit(Method: "POST", Url: "/api/v2/items", Headers: "X-Token: abc\r\n", Body: "hello");
        var validation = engine.Validate(AppPlan(edit), null);

        Assert.True(validation.IsValid, validation.FailureCode);
        var preview = validation.Preview!;
        Assert.Null(preview.FramedBytes);
        Assert.Null(preview.ModifiedPayload);
        Assert.Equal(0, preview.OriginalLength);
        Assert.Equal(0, preview.ModifiedLength);
        Assert.Equal(0, preview.LengthDelta);
        Assert.Empty(preview.AppliedRepairers);
        Assert.Empty(preview.Issues);
        Assert.Equal(4, preview.FieldChanges.Count);
        Assert.Equal("http.request.method", preview.FieldChanges[0].FilterName);
        Assert.Equal("POST", preview.FieldChanges[0].After);
        Assert.Equal("http.request.uri", preview.FieldChanges[1].FilterName);
        Assert.Equal("/api/v2/items", preview.FieldChanges[1].After);
        Assert.Equal("http.request.headers", preview.FieldChanges[2].FilterName);
        Assert.Equal("http.request.body", preview.FieldChanges[3].FilterName);
        Assert.Contains("method=POST", preview.DiffSummary, StringComparison.Ordinal);
        Assert.Contains("url=/api/v2/items", preview.DiffSummary, StringComparison.Ordinal);
        Assert.Contains("headers=14B", preview.DiffSummary, StringComparison.Ordinal);
        Assert.Contains("body=5B", preview.DiffSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildPlan_CarriesAppEditAndLeavesByteOpsEmpty()
    {
        var engine = new ModificationEngine(clock: new FakeClock(Start));
        var edit = new BreakpointEdit(Url: "/changed");
        var request = new ModificationPlanRequest(
            SessionId: 5,
            SourcePacketId: null,
            SourceExchangeId: 9,
            MutationPlane.Application,
            ModificationChannel.BreakpointResume,
            AppEdit: edit);

        var plan = engine.BuildPlan(request, null, null);

        Assert.Equal(edit, plan.AppEdit);
        Assert.Equal(MutationPlane.Application, plan.Plane);
        Assert.Equal(ModificationChannel.BreakpointResume, plan.Channel);
        Assert.Empty(plan.ResolvedOps);
        Assert.Equal(9L, plan.SourceExchangeId);
        Assert.Null(plan.SourcePacketId);
    }

    [Fact]
    public async Task ExecuteAsync_BreakpointResume_ValidatesDependenciesAndResumesWithEdit()
    {
        var ct = TestContext.Current.CancellationToken;
        var edit = new BreakpointEdit(Method: "PUT", Body: "patched");
        var plan = AppPlan(edit);

        var noController = new ModificationEngine(clock: new FakeClock(Start));
        var validation = noController.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);
        var unsupported = await noController.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan),
            ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", unsupported.Error.Code);

        var manager = new BreakpointManager(clock: new FakeClock(Start));
        var engine = new ModificationEngine(clock: new FakeClock(Start), breakpoints: manager);
        var missing = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal("mod.breakpoint_missing", missing.Error!.Code);
        Assert.Equal(ErrorKind.Validation, missing.Error.Kind);

        var gone = await engine.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan, pauseId: Guid.NewGuid()),
            ct);
        Assert.False(gone.IsSuccess);
        Assert.Equal("mod.breakpoint_gone", gone.Error!.Code);

        var wait = manager.WaitAsync(new BreakpointRequest("Request", "PUT /api/v2/items"), ct);
        var session = Assert.Single(manager.Active);
        var result = await engine.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan, pauseId: session.PauseId),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Equal(session.PauseId, result.BreakpointPauseId);
        Assert.Null(result.EmittedFrame);
        var decision = await wait;
        Assert.Equal(BreakpointVerdict.Resume, decision.Verdict);
        Assert.Equal(edit, decision.Edit);
        Assert.Empty(manager.Active);
    }

    [Fact]
    public async Task Service_BreakpointResume_RollsBackOriginalOnValidationFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.BreakpointResume,
            AppEdit: null);
        var plan = await fixture.Service.PlanAsync(request, ct);
        var wait = fixture.Breakpoints.WaitAsync(new BreakpointRequest("Request", "GET /api"), ct);
        var session = Assert.Single(fixture.Breakpoints.Active);

        var result = await fixture.Service.ExecuteAsync(
            plan,
            new ModificationExecutionOptions(BreakpointPauseId: session.PauseId),
            ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.Equal("mod.validation_failed", result.Error!.Code);
        var decision = await wait;
        Assert.Equal(BreakpointVerdict.Resume, decision.Verdict);
        Assert.Null(decision.Edit);
        Assert.Empty(fixture.Breakpoints.Active);
        Assert.Empty(fixture.Service.ActiveBreakpoints);
    }

    [Fact]
    public async Task Service_BreakpointResume_ResumesWithEditAndArmsExchangeWatch()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var edit = new BreakpointEdit(Url: "/api/v2/items", Body: "hello");
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.BreakpointResume,
            AppEdit: edit);
        var plan = await fixture.Service.PlanAsync(request, ct);
        var wait = fixture.Breakpoints.WaitAsync(new BreakpointRequest("Request", "POST /api"), ct);
        var session = Assert.Single(fixture.Service.ActiveBreakpoints);

        var result = await fixture.Service.ExecuteAsync(
            plan,
            new ModificationExecutionOptions(BreakpointPauseId: session.PauseId, ArmRecapture: true),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Null(result.EmittedFrame);
        var decision = await wait;
        Assert.Equal(BreakpointVerdict.Resume, decision.Verdict);
        Assert.Equal(edit, decision.Edit);
        Assert.Empty(fixture.Breakpoints.Active);

        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Released, lineage!.State);
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Modified && node.Summary is not null && node.Summary.Contains("app edit:", StringComparison.Ordinal));
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Released);

        var watch = Assert.Single(fixture.Correlator.ActiveWatches);
        Assert.Equal(RecaptureTarget.ProxyExchange, watch.Target);
        Assert.Equal(RecaptureMatchPolicy.TokenFirst, watch.Policy);
        Assert.Equal(ModificationChannel.BreakpointResume, watch.Channel);
        Assert.Null(watch.ExpectedFingerprint);
        Assert.Equal(0, watch.ExpectedLength);
        Assert.Equal(7L, watch.OriginExchangeId);
    }

    private static ModificationPlan AppPlan(BreakpointEdit? edit) =>
        new(
            Guid.NewGuid(),
            null,
            SessionId: 5,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.BreakpointResume,
            [],
            new RepairOptions(),
            null,
            null,
            null,
            Start,
            null,
            edit);
}
