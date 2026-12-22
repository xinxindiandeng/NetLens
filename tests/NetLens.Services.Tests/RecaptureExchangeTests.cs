namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Recapture;
using Xunit;

public sealed class RecaptureExchangeTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TryCorrelateExchange_MatchesProxyWatchAndWritesLineage()
    {
        var ct = TestContext.Current.CancellationToken;
        var body = Encoding.UTF8.GetBytes("{\"id\":42,\"name\":\"exchange-test\"}");
        var clock = new FakeClock(Start);
        var log = new CollectingLogSink();
        using var sessions = new InMemorySessionStore(clock);
        var store = new InMemoryLineageStore(clock);
        var bus = new TypedEventBus();
        var correlator = new RecaptureCorrelationService(new RecaptureMatcher(), store, sessions, bus, clock, log);
        var lineageId = Guid.NewGuid();
        await store.EnsureLineageAsync(
            ModificationTestData.Seed(lineageId, sessionId: 7, rootExchangeId: 42, now: Start),
            ct);
        var fp = PayloadFingerprint.Compute(body, 256);

        RecaptureLinkedEvent? linked = null;
        using var sub = bus.Subscribe<RecaptureLinkedEvent>((evt, _) =>
        {
            linked = evt;
            return ValueTask.CompletedTask;
        });

        var exchange = ModificationTestData.RequestExchange(42, Start, body, flowId: 7);
        Assert.Null(await correlator.TryCorrelateExchangeAsync(exchange, ct));

        var expectation = ModificationTestData.Expectation(
            lineageId,
            7,
            Start,
            RecaptureTarget.ProxyExchange,
            fp,
            body.Length,
            originExchangeId: 42,
            plane: MutationPlane.Application,
            channel: ModificationChannel.ProxyRewrite,
            policy: RecaptureMatchPolicy.TokenFirst,
            minConfidence: 0.6);
        await correlator.ArmWatchAsync(expectation, ct);

        var link = await correlator.TryCorrelateExchangeAsync(exchange, ct);

        Assert.NotNull(link);
        Assert.Equal(RecaptureTarget.ProxyExchange, link!.ReCaptured.Kind);
        Assert.Equal(42, link.ReCaptured.ExchangeId);
        Assert.Equal(7, link.ReCaptured.FlowId);
        Assert.Equal(1d, link.Confidence, 6);
        var stored = await store.GetAsync(lineageId, ct);
        Assert.NotNull(stored);
        Assert.Equal(ModificationStage.Correlated, stored!.State);
        var node = Assert.Single(stored.Nodes);
        Assert.Equal(LineageNodeKind.Recaptured, node.Kind);
        Assert.Equal(42, node.ExchangeId);
        Assert.NotNull(linked);
        Assert.Equal(lineageId, linked!.LineageId);
        Assert.Empty(correlator.ActiveWatches);
        Assert.Null(await correlator.TryCorrelateExchangeAsync(ModificationTestData.RequestExchange(99, Start, body), ct));
    }
}
