namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Boundary;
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

    [Fact]
    public async Task ExchangeNotifier_PostsBatchEventOnlyWhenWebHookRuns()
    {
        var ct = TestContext.Current.CancellationToken;
        var inner = new CountingExchangeSink();
        var dispatcher = new RecordingDispatcher();
        var notifier = new WebHookExchangeNotifier(inner, dispatcher);
        var started = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        var exchange = new Exchange
        {
            Request = new HttpRequestData("GET", "https", "example.com", "/api", "x=1", "HTTP/2", new HttpHeaders(), BodyPayload.Empty, started),
            Response = new HttpResponseData(200, "OK", "HTTP/2", new HttpHeaders(), BodyPayload.Empty, started, IsComplete: true),
        };

        // 未启动：只落库，不外发。
        await notifier.SubmitAsync([exchange], ct);
        Assert.Equal(1, inner.Submits);
        Assert.False(dispatcher.Payload.IsCompleted, "WebHook 未启动时不应外发回调");

        // 启动后：落库成功再外发一条批事件。
        await dispatcher.StartAsync("https://example.com/hook", ct);
        await notifier.SubmitAsync([exchange], ct);
        var payload = await dispatcher.Payload.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(2, inner.Submits);
        Assert.Contains(WebHookExchangeNotifier.EventName, payload, StringComparison.Ordinal);
        Assert.Contains("/api", payload, StringComparison.Ordinal);
        Assert.Contains("\"status\":200", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mitm_HttpsDecrypt_WebHookDeny_Returns403WithoutForwardingRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-webhook-mitm-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens WebHook MITM Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));

        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
        // 上游只完成 TLS 握手：解密后的请求被决策拒绝，不应有任何请求字节到达上游。
        var upstreamTask = Task.Run(async () =>
        {
            var received = 0;
            try
            {
                using var accepted = await upstream.AcceptTcpClientAsync(ct);
                using var tls = new SslStream(accepted.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = upstreamCert }, ct);
                var buffer = new byte[4096];
                int read;
                while ((read = await tls.ReadAsync(buffer, ct)) > 0)
                {
                    received += read;
                }
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException)
            {
                // 审计 AUD-08：拒绝路径直接中断上游连接，若代理侧有未读入站数据（如 TLS 1.3 NewSessionTicket），
                // 关闭会表现为 RST（IOException）。语义保证是"没有任何请求字节到达上游"，按已收字节数判定。
            }

            return received;
        }, ct);

        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        using var http = new HttpClient(new StubHandler(_ => Json(HttpStatusCode.OK, "{\"decision\":\"deny\",\"reason\":\"外部拒绝\"}")));
        var gate = new AutomationGate();
        using var dispatcher = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(2));
        await dispatcher.StartAsync("https://example.com/hook", ct);

        using var proxy = new HttpProxyServer(log: log, clock: clock, certificates: ca, webHook: dispatcher, automationGate: gate);
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                EnableHttpsInterception = true,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var raw = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await raw.FlushAsync(ct);
        var established = Encoding.ASCII.GetString(await ReadUntilAsync(raw, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", established, StringComparison.Ordinal);

#pragma warning disable CA5359 // 测试客户端只需确认代理完成了证书签发与握手，信任链由 CA 单测覆盖。
        using var clientTls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        await clientTls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1" }, ct);
        await clientTls.WriteAsync(
            Encoding.ASCII.GetBytes("GET /secret HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
            ct);
        await clientTls.FlushAsync(ct);

        var response = Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, ct));
        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.True(log.HasEvent(LogEvents.WebHookDecisionApplied), "HTTPS 解密路径拒绝时应记录 HOK-1002");
        Assert.Equal(0, await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct));
        await proxy.StopAsync(ct);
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

    private static async Task<byte[]> ReadUntilAsync(Stream stream, byte[] marker, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        using var buffer = new MemoryStream();
        var single = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(single, cts.Token);
            if (read == 0)
            {
                throw new IOException("连接在读取到标记前结束。");
            }

            buffer.WriteByte(single[0]);
            var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
            if (bytes.EndsWith(marker))
            {
                return bytes.ToArray();
            }
        }
    }

    /// <summary>只计数的宿主 Exchange 接收器（验证落库先于外发）。</summary>
    private sealed class CountingExchangeSink : IExchangeSink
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

    /// <summary>记录载荷的假 WebHook 分发器（只关心 <c>NotifyAsync</c> 是否被调用）。</summary>
    private sealed class RecordingDispatcher : IWebHookDispatcher
    {
        private readonly TaskCompletionSource<string> _payload = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsRunning { get; private set; }

        public string TargetUrl => IsRunning ? "https://example.com/hook" : string.Empty;

        public WebHookStats Stats => new(0, 0, 0);

        public Task<string> Payload => _payload.Task;

        public Task StartAsync(string targetUrl, CancellationToken ct = default)
        {
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct = default)
        {
            IsRunning = false;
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
            Task.FromResult(new AutomationDecision(AutomationDecisionKind.Allow, "ok"));
    }
}
