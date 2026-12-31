namespace NetLens.Services.Tests;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Automation;
using Xunit;

/// <summary>
/// WebHook 规则匹配引擎测试（F268）：默认规则只回调 5xx、协议裸词与组合条件、无法解析的规则按跳过并记 HOK-2004、
/// 没有启用规则时不过滤，以及回调包装器只外发命中规则的事务。
/// </summary>
public sealed class WebHookRuleEngineTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DefaultRules_MatchOnlyServerErrors()
    {
        var engine = new WebHookRuleEngine(new InMemoryAutomationRuleStore());

        Assert.True(engine.IsMatch(ExchangeOf(500)));
        Assert.False(engine.IsMatch(ExchangeOf(200)));
        Assert.False(engine.IsMatch(ExchangeOf(null)));

        var filtered = engine.Filter([ExchangeOf(200), ExchangeOf(503), ExchangeOf(404)]);
        Assert.Single(filtered);
        Assert.Equal(503, filtered[0].Response!.StatusCode);
    }

    [Fact]
    public void ProtocolToken_MatchesProtocolPrefixOrScheme()
    {
        var store = NewStoreWithRule("http", out _);
        var engine = new WebHookRuleEngine(store);

        Assert.True(engine.IsMatch(ExchangeOf(200, protocol: "http/1.1")));
        Assert.True(engine.IsMatch(ExchangeOf(200, protocol: "http/2")));
        Assert.True(engine.IsMatch(ExchangeOf(200, protocol: "unknown", scheme: "http")));
        Assert.False(engine.IsMatch(ExchangeOf(200, protocol: "dns", scheme: "udp")));
    }

    [Fact]
    public void CombinedTerms_EvaluateAndOrLeftToRight()
    {
        var store = NewStoreWithRule(
            "http.host contains api.example.com && http.request.method == POST || http.response.code >= 500",
            out _);
        var engine = new WebHookRuleEngine(store);

        Assert.True(engine.IsMatch(ExchangeOf(200, method: "POST", host: "api.example.com")));
        Assert.False(engine.IsMatch(ExchangeOf(200, method: "GET", host: "api.example.com")));
        Assert.True(engine.IsMatch(ExchangeOf(500, method: "GET", host: "static.example.com")));
        Assert.False(engine.IsMatch(ExchangeOf(200, method: "GET", host: "static.example.com")));
    }

    [Fact]
    public void ResponseCodeTerm_DoesNotMatchWhenResponseMissing()
    {
        var store = NewStoreWithRule("http.response.code != 200", out _);
        var engine = new WebHookRuleEngine(store);

        Assert.False(engine.IsMatch(ExchangeOf(null)));
        Assert.True(engine.IsMatch(ExchangeOf(404)));
    }

    [Fact]
    public void UnparsableRule_IsSkippedAndLoggedOnce()
    {
        // tcp.flags.syn 不在交换级字段表内（都是包级字段），按无法解析处理：跳过该规则并记 HOK-2004。
        var store = NewStoreWithRule("tcp.flags.syn == 1", out _);
        var log = new CollectingLogSink();
        var engine = new WebHookRuleEngine(store, log);

        Assert.False(engine.IsMatch(ExchangeOf(200)));
        Assert.False(engine.IsMatch(ExchangeOf(200)));
        Assert.Equal(1, engine.InvalidRules);

        var warnings = log.Entries.Count(entry => entry.EventId == LogEvents.WebHookRuleInvalid);
        Assert.Equal(1, warnings);
    }

    [Fact]
    public void NoEnabledRules_KeepsWholeBatch()
    {
        var store = new InMemoryAutomationRuleStore();
        store.SetEnabled(store.Snapshot(AutomationDomain.WebHook).Select(rule => rule.Id), false);
        var engine = new WebHookRuleEngine(store);

        var exchanges = new[] { ExchangeOf(200), ExchangeOf(500) };
        Assert.Same(exchanges, engine.Filter(exchanges));
    }

    [Fact]
    public async Task Notifier_OnlyPostsBatchesContainingMatchedExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new WebHookRuleEngine(new InMemoryAutomationRuleStore());
        var inner = new CountingSink();
        var dispatcher = new RecordingDispatcher();
        var notifier = new WebHookExchangeNotifier(inner, dispatcher, rules: engine);
        await dispatcher.StartAsync("https://example.com/hook", ct);

        // 本批全是 2xx：落库照常，但不外发（默认规则「响应 5xx 回调」不命中）。
        await notifier.SubmitAsync([ExchangeOf(200)], ct);
        Assert.Equal(1, inner.Submits);
        Assert.False(dispatcher.Payload.IsCompleted, "未命中规则不应触发回调");

        // 同批中含 5xx：载荷只带命中项。
        await notifier.SubmitAsync([ExchangeOf(200), ExchangeOf(502)], ct);
        var payload = await dispatcher.Payload.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Contains("\"status\":502", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("\"status\":200", payload, StringComparison.Ordinal);
        Assert.Equal(2, inner.Submits);
    }

    // 关掉默认规则后只留一条自定义规则，避免默认「5xx」规则干扰判定。
    private static InMemoryAutomationRuleStore NewStoreWithRule(string match, out AutomationRule rule)
    {
        var store = new InMemoryAutomationRuleStore();
        store.SetEnabled(store.Snapshot(AutomationDomain.WebHook).Select(item => item.Id), false);
        rule = store.Add(AutomationDomain.WebHook, "测试规则", match);
        return store;
    }

    private static Exchange ExchangeOf(
        int? status,
        string method = "GET",
        string host = "example.com",
        string protocol = "http/1.1",
        string scheme = "https")
    {
        var request = new HttpRequestData(method, scheme, host, "/api/items", "page=1", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, At);
        return new Exchange
        {
            Protocol = protocol,
            Request = request,
            Response = status is { } code
                ? new HttpResponseData(code, "OK", "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, At, IsComplete: true)
                : null,
        };
    }

    /// <summary>只计数的宿主交换接收器。</summary>
    private sealed class CountingSink : IExchangeSink
    {
        public int Submits { get; private set; }

        public ValueTask SubmitAsync(IReadOnlyList<Exchange> exchanges, CancellationToken ct)
        {
            Submits++;
            return ValueTask.CompletedTask;
        }

        public ValueTask SubmitWebSocketMessagesAsync(long exchangeId, IReadOnlyList<WebSocketMessage> messages, CancellationToken ct) =>
            ValueTask.CompletedTask;
    }

    /// <summary>记录回调载荷的假 WebHook 分发器（只关心 NotifyAsync 首次调用）。</summary>
    private sealed class RecordingDispatcher : IWebHookDispatcher
    {
        private readonly TaskCompletionSource<string> _payload = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _running;

        public bool IsRunning => _running;

        public string TargetUrl => _running ? "https://example.com/hook" : string.Empty;

        public WebHookStats Stats => new(0, 0, 0);

        public Task<string> Payload => _payload.Task;

        public Task StartAsync(string targetUrl, CancellationToken ct = default)
        {
            _running = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct = default)
        {
            _running = false;
            return Task.CompletedTask;
        }

        public Task<AutomationDispatchResult> TestAsync(string targetUrl, CancellationToken ct = default) =>
            Task.FromResult(new AutomationDispatchResult(true, 200, "ok", 0));

        public Task<AutomationDispatchResult> NotifyAsync(string payloadJson, CancellationToken ct = default)
        {
            _payload.TrySetResult(payloadJson);
            return Task.FromResult(new AutomationDispatchResult(true, 200, "ok", 0));
        }

        public Task<AutomationDecision> DecideAsync(string payloadJson, CancellationToken ct = default) =>
            Task.FromResult(AutomationDecision.Fallback("未实现"));
    }
}
