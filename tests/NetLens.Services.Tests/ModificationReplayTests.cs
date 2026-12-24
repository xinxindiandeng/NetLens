namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// 重放重发通道（主文档 §13.5.1 <c>ReplayResend</c>）：改包引擎在 <see cref="IReplayEngine"/> 上以
/// （可选语义编辑后的）源会话请求重放/新建连接发送，回执进入 <see cref="ModificationStage.Sent"/> 并携带重放汇总；
/// 缺重放引擎 → <c>mod.channel_unavailable</c>，缺源会话 → <c>mod.exchange_missing</c>，重放失败透传重放错误。
/// </summary>
public sealed class ModificationReplayTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_ReplayResend_RequiresReplayEngineAndSourceExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = ReplayPlan(new BreakpointEdit(Url: "/api/v2/items"));
        var noEngine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)));
        var validation = noEngine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);

        var unsupported = await noEngine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ModificationStage.Failed, unsupported.Stage);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", unsupported.Error.Code);

        var replay = new RecordingReplayEngine(new FakeClock(Start));
        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)),
            replay: replay);
        var missing = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ModificationStage.Failed, missing.Stage);
        Assert.Equal(ErrorKind.Validation, missing.Error!.Kind);
        Assert.Equal("mod.exchange_missing", missing.Error.Code);
        Assert.Empty(replay.Requests);
        Assert.Null(missing.Replay);
    }

    [Fact]
    public async Task ExecuteAsync_ReplayResend_WithAppEdit_ResendsEditedRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        var replay = new RecordingReplayEngine(new FakeClock(Start));
        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)),
            replay: replay);
        var edit = new BreakpointEdit(
            Method: "POST",
            Url: "/api/v2/items?page=2",
            Headers: "X-Token: abc\r\n",
            Body: "patched");
        var plan = ReplayPlan(edit);
        var validation = engine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);

        var request = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", "page=1", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var exchange = new ExchangeSnapshot(7, 5, 3, null, request, null, Start);
        var target = new Endpoint(IPAddress.Loopback, 8080);
        var options = new ReplayOptions(RepeatCount: 3);
        var ctx = ModificationEngineTests.Context(plan, target: target) with
        {
            SourceExchange = exchange,
            ReplayOptions = options,
        };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Sent, result.Stage);
        Assert.Equal(ModificationChannel.ReplayResend, result.Channel);
        Assert.Null(result.EmittedFrame);
        Assert.NotNull(result.Send);
        Assert.NotNull(result.Replay);
        Assert.Equal(1, result.Replay!.Succeeded);
        Assert.Equal(0, result.Replay.Failed);
        Assert.Equal(ModificationStage.Sent, result.Stage);
        var rewritten = result.RewrittenRequest;
        Assert.NotNull(rewritten);
        Assert.Equal("POST", rewritten!.Method);
        Assert.Equal("/api/v2/items", rewritten.Path);
        Assert.Equal("page=2", rewritten.QueryString);
        Assert.Equal("patched", rewritten.Body.AsText());
        Assert.Equal("GET", request.Method);
        Assert.Null(request.Headers.Get("X-Token"));

        var sent = Assert.Single(replay.Requests);
        Assert.Equal("/api/v2/items", sent.Request.Path);
        Assert.Equal("POST", sent.Request.Method);
        Assert.Equal("patched", sent.Request.Body.AsText());
        Assert.Equal(target, sent.TargetEndpoint);
        Assert.Equal(options, sent.Options);
    }

    [Fact]
    public async Task ExecuteAsync_ReplayResend_WithoutAppEdit_ResendsOriginalRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        var replay = new RecordingReplayEngine(new FakeClock(Start));
        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)),
            replay: replay);
        var plan = ReplayPlan(null);
        var validation = engine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);
        Assert.Equal("replay resend: original request", validation.Preview!.DiffSummary);
        Assert.Empty(validation.Preview.FieldChanges);

        var request = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var exchange = new ExchangeSnapshot(7, 5, 3, null, request, null, Start);
        var ctx = ModificationEngineTests.Context(plan) with { SourceExchange = exchange };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Sent, result.Stage);
        Assert.NotNull(result.RewrittenRequest);
        Assert.Equal("/api/v1/items", result.RewrittenRequest!.Path);
        var sent = Assert.Single(replay.Requests);
        Assert.Equal("/api/v1/items", sent.Request.Path);
        Assert.Null(sent.TargetEndpoint);
        Assert.Null(sent.Options);
    }

    [Fact]
    public async Task ExecuteAsync_ReplayResend_AppEditWithoutRewriteEngine_FailsUnavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var replay = new RecordingReplayEngine(new FakeClock(Start));
        var engine = new ModificationEngine(clock: new FakeClock(Start), replay: replay);
        var plan = ReplayPlan(new BreakpointEdit(Url: "/api/v2/items"));
        var validation = engine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);
        var request = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var ctx = ModificationEngineTests.Context(plan) with { SourceExchange = new ExchangeSnapshot(7, 5, 3, null, request, null, Start) };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, result.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", result.Error.Code);
        Assert.Empty(replay.Requests);
    }

    [Fact]
    public async Task ExecuteAsync_ReplayResend_ReplayFailure_ReturnsFailedWithReplayError()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(Start);
        var replay = new RecordingReplayEngine(clock)
        {
            NextResult = new ReplayResendResult(
                false,
                new ReplaySummary(1, 1, 0, 1, 0, 0, TimeSpan.Zero, false, [], "重放发送失败：connection refused"),
                new SendResult(Guid.NewGuid(), SendTransport.Tcp, 0, 1, 0, TimeSpan.Zero, true, Start, new ErrorInfo(ErrorKind.Network, "send.connect_failed", "connection refused")),
                new Endpoint(IPAddress.Loopback, 8080),
                new ErrorInfo(ErrorKind.Network, "send.connect_failed", "connection refused")),
        };
        var engine = new ModificationEngine(
            clock: clock,
            rewrite: new RewriteEngine(clock: clock),
            replay: replay);
        var plan = ReplayPlan(new BreakpointEdit(Body: "patched"));
        var validation = engine.Validate(plan, null);
        var request = new HttpRequestData("POST", "http", "api.example.com", "/api/items", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var ctx = ModificationEngineTests.Context(plan) with { SourceExchange = new ExchangeSnapshot(7, 5, 3, null, request, null, Start) };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.Equal(ErrorKind.Network, result.Error!.Kind);
        Assert.Equal("send.connect_failed", result.Error.Code);
        Assert.Null(result.Send);
        Assert.Null(result.Replay);
        Assert.Single(replay.Requests);
    }

    [Fact]
    public async Task Service_ReplayResend_SendsAndArmsFlowWindowWatch()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ReplayResend,
            AppEdit: new BreakpointEdit(Url: "/api/v2/items"));
        var plan = await fixture.Service.PlanAsync(request, ct);
        var source = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var exchange = new ExchangeSnapshot(7, 1, 3, null, source, null, Start);
        var target = new Endpoint(IPAddress.Loopback, 8080);
        var replayOptions = new ReplayOptions(RepeatCount: 2);

        var result = await fixture.Service.ExecuteAsync(
            plan,
            new ModificationExecutionOptions(
                ArmRecapture: true,
                TargetEndpoint: target,
                SourceExchange: exchange,
                Replay: replayOptions),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Sent, result.Stage);
        Assert.Equal(ModificationChannel.ReplayResend, result.Channel);
        Assert.Null(result.EmittedFrame);
        Assert.NotNull(result.Send);
        Assert.NotNull(result.Replay);
        Assert.Equal(1, result.Replay!.Succeeded);
        Assert.Equal("/api/v2/items", result.RewrittenRequest!.Path);

        var sent = Assert.Single(fixture.Replay.Requests);
        Assert.Equal("/api/v2/items", sent.Request.Path);
        Assert.Equal(target, sent.TargetEndpoint);
        Assert.Equal(replayOptions, sent.Options);

        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Sent, lineage!.State);
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Modified && node.Summary == "app edit: url=/api/v2/items");
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Sent);

        var watch = Assert.Single(fixture.Correlator.ActiveWatches);
        Assert.Equal(RecaptureTarget.ProxyExchange, watch.Target);
        Assert.Equal(RecaptureMatchPolicy.FlowAndWindow, watch.Policy);
        Assert.Equal(ModificationChannel.ReplayResend, watch.Channel);
        Assert.Null(watch.ExpectedFingerprint);
        Assert.Equal(0, watch.ExpectedLength);
        Assert.Equal(7L, watch.OriginExchangeId);
    }

    [Fact]
    public async Task Service_ReplayResend_MissingSourceExchange_FailsWithValidation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ReplayResend,
            AppEdit: new BreakpointEdit(Url: "/api/v2"));
        var plan = await fixture.Service.PlanAsync(request, ct);

        var result = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(), ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.Equal("mod.exchange_missing", result.Error!.Code);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.Empty(fixture.Replay.Requests);
        Assert.Empty(fixture.Correlator.ActiveWatches);
        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Failed, lineage!.State);
    }

    private static ModificationPlan ReplayPlan(BreakpointEdit? edit) =>
        new(
            Guid.NewGuid(),
            null,
            SessionId: 5,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ReplayResend,
            [],
            new RepairOptions(),
            null,
            null,
            null,
            Start,
            null,
            edit);
}

/// <summary>测试用重放引擎：记录收到的重放请求并返回预设或成功的回执。</summary>
internal sealed class RecordingReplayEngine : IReplayEngine
{
    private readonly IClock _clock;
    private readonly List<ReplayResendRequest> _requests = [];

    public RecordingReplayEngine(IClock clock) => _clock = clock;

    public IReadOnlyList<ReplayResendRequest> Requests => _requests;

    public ReplayResendResult? NextResult { get; set; }

    public ValueTask<ReplayResendResult> ResendRequestAsync(ReplayResendRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _requests.Add(request);
        if (NextResult is { } preset)
        {
            return ValueTask.FromResult(preset);
        }

        var at = _clock.UtcNow;
        var send = new SendResult(Guid.NewGuid(), SendTransport.Tcp, 1, 0, 64, TimeSpan.Zero, false, at);
        var summary = new ReplaySummary(1, 1, 1, 0, 0, 64, TimeSpan.Zero, false, [], null);
        return ValueTask.FromResult(new ReplayResendResult(true, summary, send, request.TargetEndpoint));
    }
}
