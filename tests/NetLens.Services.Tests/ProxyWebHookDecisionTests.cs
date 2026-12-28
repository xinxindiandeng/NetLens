namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Automation;
using NetLens.Modules.Proxy;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// F74：WebHook 外部决策在明文 HTTP 转发侧生效——拒绝阻断（403）、放行让位内置规则、回落（Fallback）走内置规则，
/// 以及未接管时不调用外部决策。
/// </summary>
public sealed class ProxyWebHookDecisionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HttpForward_WebHookDeny_BlocksWith403_WithoutTouchingUpstream()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        using var http = new HttpClient(new StubHandler(_ => Json(HttpStatusCode.OK, "{\"decision\":\"deny\",\"reason\":\"外部拒绝\"}")));
        var gate = new AutomationGate();
        using var dispatcher = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(2));
        await dispatcher.StartAsync("https://example.com/hook", ct);
        Assert.Equal(AutomationDomain.WebHook, gate.Owner);

        using var proxy = new HttpProxyServer(log: log, clock: clock, webHook: dispatcher, automationGate: gate);
        var proxyPort = await StartProxyAsync(proxy, ct);

        var response = await SendAsync(proxyPort, $"GET http://127.0.0.1:{upstreamPort}/deny HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n", ct);

        await proxy.StopAsync(ct);
        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.True(log.HasEvent(LogEvents.WebHookDecisionApplied), "拒绝时应记录 HOK-1002");
        // 外部拒绝后不应建立上游连接。
        using var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var acceptTask = upstream.AcceptTcpClientAsync(acceptCts.Token).AsTask();
        var accepted = await Task.WhenAny(acceptTask, Task.Delay(TimeSpan.FromMilliseconds(300), ct)) == acceptTask;
        await acceptCts.CancelAsync();
        Assert.False(accepted);
    }

    [Fact]
    public async Task HttpForward_WebHookAllow_ForwardsAndSkipsBuiltInMockResponseRule()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstream.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer, ct);
            Assert.True(read > 0);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\nupstream-ok"), ct);
            await stream.FlushAsync(ct);
        }, ct);

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        using var http = new HttpClient(new StubHandler(_ => Json(HttpStatusCode.OK, "{\"decision\":\"allow\"}")));
        var gate = new AutomationGate();
        using var dispatcher = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(2));
        await dispatcher.StartAsync("https://example.com/hook", ct);

        // 内置回复器规则本应直接回 201；WebHook 放行后接管请求域，该规则必须让位。
        var store = new InMemoryRuleStore();
        await store.UpsertAsync(MockRule("/mock"), ct);
        using var proxy = new HttpProxyServer(
            log: log,
            clock: clock,
            blocker: new RuleRequestBlocker(store),
            webHook: dispatcher,
            automationGate: gate);
        var proxyPort = await StartProxyAsync(proxy, ct);

        var response = await SendAsync(proxyPort, $"GET http://127.0.0.1:{upstreamPort}/mock HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n", ct);

        await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await proxy.StopAsync(ct);
        Assert.Contains("upstream-ok", response, StringComparison.Ordinal);
        Assert.DoesNotContain("已由本地规则回包", response, StringComparison.Ordinal);
        Assert.True(log.HasEvent(LogEvents.WebHookDecisionApplied), "放行时应记录 HOK-1002");
    }

    [Fact]
    public async Task HttpForward_WebHookFallback_FallsBackToBuiltInRules()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var gate = new AutomationGate();
        using var dispatcher = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(2));
        await dispatcher.StartAsync("https://example.com/hook", ct);

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(MockRule("/mock"), ct);
        using var proxy = new HttpProxyServer(
            log: log,
            clock: clock,
            blocker: new RuleRequestBlocker(store),
            webHook: dispatcher,
            automationGate: gate);
        var proxyPort = await StartProxyAsync(proxy, ct);

        var response = await SendAsync(proxyPort, $"GET http://127.0.0.1:{upstreamPort}/mock HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n", ct);

        await proxy.StopAsync(ct);
        Assert.Contains("201", response, StringComparison.Ordinal);
        Assert.Contains("已由本地规则回包", response, StringComparison.Ordinal);
        Assert.True(log.HasEvent(LogEvents.RuleWebHookFallback), "回落时应记录 RUL-2006");
        Assert.False(log.HasEvent(LogEvents.WebHookDecisionApplied), "回落不计入外部决策命中");
    }

    [Fact]
    public async Task HttpForward_WebHookNotRunning_SkipsDecisionAndUsesBuiltInRules()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var calls = 0;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            Interlocked.Increment(ref calls);
            return Json(HttpStatusCode.OK, "{\"decision\":\"deny\"}");
        }));
        var gate = new AutomationGate();
        using var dispatcher = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(2));

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(MockRule("/mock"), ct);
        using var proxy = new HttpProxyServer(
            log: log,
            clock: clock,
            blocker: new RuleRequestBlocker(store),
            webHook: dispatcher,
            automationGate: gate);
        var proxyPort = await StartProxyAsync(proxy, ct);

        var response = await SendAsync(proxyPort, $"GET http://127.0.0.1:{upstreamPort}/mock HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n", ct);

        await proxy.StopAsync(ct);
        Assert.Equal(0, Volatile.Read(ref calls));
        Assert.Contains("201", response, StringComparison.Ordinal);
        Assert.Contains("已由本地规则回包", response, StringComparison.Ordinal);
        Assert.False(log.HasEvent(LogEvents.WebHookDecisionApplied));
    }

    private static RuleDefinition MockRule(string path) => new()
    {
        Id = Guid.NewGuid(),
        Name = "回复器",
        Enabled = true,
        Priority = 10,
        Scope = RuleScope.AppPlane,
        Phase = RulePhase.Request,
        Condition = new RuleCondition { PathRegex = path },
        Actions =
        [
            new ActionDescriptor(
                "mock-response",
                JsonSerializer.SerializeToElement(new { statusCode = 201, body = "已由本地规则回包" })),
        ],
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private static async Task<int> StartProxyAsync(HttpProxyServer proxy, CancellationToken ct)
    {
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);
        return proxy.Snapshot().Port;
    }

    private static async Task<string> SendAsync(int proxyPort, string request, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await stream.FlushAsync(ct);
        return Encoding.UTF8.GetString(await ReadToEndAsync(stream, ct));
    }

    private static async Task<byte[]> ReadToEndAsync(Stream stream, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(chunk, cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }

            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }
}
