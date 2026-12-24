namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// 应用平面重写通道（主文档 §13.5.1 <c>ProxyRewrite</c>）：改包引擎以一次性 <see cref="RuleDefinition"/>
/// 调用 <see cref="IRewriteEngine"/>（由 <see cref="ModificationEngine"/> 从 <see cref="BreakpointEdit"/> 构造 <c>rewrite-request</c> 动作），
/// 回执携带改写后的请求/响应；缺引擎 → <c>mod.channel_unavailable</c>，缺源会话 → <c>mod.exchange_missing</c>，无变更 → <c>mod.rewrite_noop</c>。
/// </summary>
public sealed class ModificationRewriteTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_ProxyRewrite_RequiresEngineAndSourceExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = RewritePlan(new BreakpointEdit(Method: "POST"));
        var noEngine = new ModificationEngine(clock: new FakeClock(Start));
        var validation = noEngine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);

        var unsupported = await noEngine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ModificationStage.Failed, unsupported.Stage);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", unsupported.Error.Code);

        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)));
        var missing = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.Validation, missing.Error!.Kind);
        Assert.Equal("mod.exchange_missing", missing.Error.Code);
        Assert.Null(missing.RewrittenRequest);
    }

    [Fact]
    public async Task ExecuteAsync_ProxyRewrite_AppliesAppEditAndReturnsRewrittenExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)));
        var edit = new BreakpointEdit(
            Method: "POST",
            Url: "/api/v2/items?page=2",
            Headers: "X-Token: abc\r\n",
            Body: "patched");
        var plan = RewritePlan(edit);
        var validation = engine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);

        var request = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", "page=1", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        request.Headers.Set("X-Keep", "yes");
        var response = new HttpResponseData(200, "OK", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start, true);
        var exchange = new ExchangeSnapshot(7, 5, 3, null, request, response, Start);
        var ctx = ModificationEngineTests.Context(plan) with { SourceExchange = exchange };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Equal(ModificationChannel.ProxyRewrite, result.Channel);
        Assert.Null(result.EmittedFrame);
        Assert.NotNull(result.RewrittenRequest);
        var rewritten = result.RewrittenRequest!;
        Assert.Equal("POST", rewritten.Method);
        Assert.Equal("/api/v2/items", rewritten.Path);
        Assert.Equal("page=2", rewritten.QueryString);
        Assert.Equal("abc", rewritten.Headers.Get("X-Token"));
        Assert.Equal("yes", rewritten.Headers.Get("X-Keep"));
        Assert.Equal("patched", rewritten.Body.AsText());
        Assert.NotNull(result.RewrittenResponse);
        Assert.Equal(200, result.RewrittenResponse!.StatusCode);
        Assert.Equal("GET", request.Method);
        Assert.Null(request.Headers.Get("X-Token"));
    }

    [Fact]
    public async Task ExecuteAsync_ProxyRewrite_NoOpEdit_ReturnsValidationFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ModificationEngine(
            clock: new FakeClock(Start),
            rewrite: new RewriteEngine(clock: new FakeClock(Start)));
        var plan = RewritePlan(new BreakpointEdit(Method: "GET"));
        var validation = engine.Validate(plan, null);
        Assert.True(validation.IsValid, validation.FailureCode);
        var request = new HttpRequestData("GET", "http", "api.example.com", "/api", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var exchange = new ExchangeSnapshot(7, 5, 3, null, request, null, Start);
        var ctx = ModificationEngineTests.Context(plan) with { SourceExchange = exchange };

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.Equal("mod.rewrite_noop", result.Error!.Code);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.Null(result.RewrittenRequest);
    }

    [Fact]
    public async Task Service_ProxyRewrite_RewritesExchangeAndArmsWatch()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var edit = new BreakpointEdit(Url: "/api/v2/items", Body: "hello");
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ProxyRewrite,
            AppEdit: edit);
        var plan = await fixture.Service.PlanAsync(request, ct);
        var source = new HttpRequestData("GET", "http", "api.example.com", "/api/v1/items", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, Start);
        var exchange = new ExchangeSnapshot(7, 1, 3, null, source, null, Start);

        var result = await fixture.Service.ExecuteAsync(
            plan,
            new ModificationExecutionOptions(ArmRecapture: true, SourceExchange: exchange),
            ct);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Equal(ModificationChannel.ProxyRewrite, result.Channel);
        Assert.Null(result.EmittedFrame);
        Assert.Equal("/api/v2/items", result.RewrittenRequest!.Path);
        Assert.Equal("hello", result.RewrittenRequest.Body.AsText());

        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Released, lineage!.State);
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Modified && node.Summary is not null && node.Summary.Contains("app edit:", StringComparison.Ordinal));
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Released);

        var watch = Assert.Single(fixture.Correlator.ActiveWatches);
        Assert.Equal(RecaptureTarget.ProxyExchange, watch.Target);
        Assert.Equal(RecaptureMatchPolicy.TokenFirst, watch.Policy);
        Assert.Equal(ModificationChannel.ProxyRewrite, watch.Channel);
        Assert.Null(watch.ExpectedFingerprint);
        Assert.Equal(0, watch.ExpectedLength);
        Assert.Equal(7L, watch.OriginExchangeId);
    }

    [Fact]
    public async Task Service_ProxyRewrite_MissingSourceExchange_FailsWithValidation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        var request = new ModificationPlanRequest(
            SessionId: 1,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ProxyRewrite,
            AppEdit: new BreakpointEdit(Url: "/api/v2"));
        var plan = await fixture.Service.PlanAsync(request, ct);

        var result = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(), ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.Equal("mod.exchange_missing", result.Error!.Code);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.Empty(fixture.Correlator.ActiveWatches);
        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Failed, lineage!.State);
    }

    private static ModificationPlan RewritePlan(BreakpointEdit edit) =>
        new(
            Guid.NewGuid(),
            null,
            SessionId: 5,
            SourcePacketId: null,
            SourceExchangeId: 7,
            MutationPlane.Application,
            ModificationChannel.ProxyRewrite,
            [],
            new RepairOptions(),
            null,
            null,
            null,
            Start,
            null,
            edit);
}
