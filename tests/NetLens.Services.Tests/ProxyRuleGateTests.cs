namespace NetLens.Services.Tests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Models;
using NetLens.Modules.Proxy;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// F251 / F252 转发侧规则闸：重定向（连接目标改写）与断点（暂停 / 中止）在规则闸与代理链路上的行为。
/// 只覆盖接线后的关键路径：协议 + 原地址匹配、端口缺省、断点阶段过滤、断点中止回 403、断点改包边界。
/// </summary>
public sealed class ProxyRuleGateTests
{
    [Fact]
    public async Task EvaluateAsync_MatchesRedirectByProtocolAndFrom()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        await store.UpsertAsync(RedirectRule(protocol: "HTTP", from: "*.example.com", to: "mirror.test:8443"), ct);
        var gate = new ProxyRuleGate(store);

        var hit = await gate.EvaluateAsync(Context("http", "api.example.com"), ct);
        Assert.True(hit.HasRedirect);
        Assert.Equal("mirror.test", hit.RedirectHost);
        Assert.Equal(8443, hit.RedirectPort);

        // 协议过滤：规则限定 HTTP，https 请求不命中（不做协议降级）。
        var miss = await gate.EvaluateAsync(Context("https", "api.example.com"), ct);
        Assert.False(miss.HasRedirect);

        // 原地址过滤：不匹配的主机不命中。
        var other = await gate.EvaluateAsync(Context("http", "other.test"), ct);
        Assert.False(other.HasRedirect);
    }

    [Fact]
    public async Task EvaluateAsync_UsesSchemeDefaultPortAndSkipsEmptyFrom()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        await store.UpsertAsync(RedirectRule(protocol: "TCP", from: "old.test", to: "mirror.test"), ct);
        var gate = new ProxyRuleGate(store);

        var hit = await gate.EvaluateAsync(Context("http", "old.test"), ct);
        Assert.Equal(80, hit.RedirectPort);

        // 「原地址」为空时规则会匹配全部请求，闸门按未命中处理，避免误改所有连接。
        var emptyStore = new InMemoryRuleStore();
        await emptyStore.UpsertAsync(RedirectRule(protocol: "TCP", from: string.Empty, to: "mirror.test"), ct);
        var empty = await new ProxyRuleGate(emptyStore).EvaluateAsync(Context("http", "old.test"), ct);
        Assert.False(empty.HasRedirect);
    }

    [Fact]
    public async Task EvaluateAsync_PausesOnlyMatchingRequestPhaseBreakpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        await store.UpsertAsync(BreakpointRule(RulePhase.Request, "^/api/"), ct);
        await store.UpsertAsync(BreakpointRule(RulePhase.Response, "^/api/"), ct);
        var gate = new ProxyRuleGate(store);

        var hit = await gate.EvaluateAsync(Context("http", "api.test", "/api/orders"), ct);
        Assert.True(hit.HasPause);
        Assert.Contains("/api/orders", hit.Pause!.Summary, StringComparison.Ordinal);

        Assert.False((await gate.EvaluateAsync(Context("http", "api.test", "/health"), ct)).HasPause);
    }

    [Fact]
    public async Task HttpForward_RedirectsConnectionToNewTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        using var original = new TcpListener(IPAddress.Loopback, 0);
        original.Start();
        var originalPort = ((IPEndPoint)original.LocalEndpoint).Port;
        using var mirror = new TcpListener(IPAddress.Loopback, 0);
        mirror.Start();
        var mirrorPort = ((IPEndPoint)mirror.LocalEndpoint).Port;
        var mirrorTask = Task.Run(async () =>
        {
            using var accepted = await mirror.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"), ct);
            await stream.FlushAsync(ct);
            return Encoding.ASCII.GetString(buffer, 0, read);
        }, ct);

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(RedirectRule(protocol: "TCP", from: $"127.0.0.1:{originalPort}", to: $"127.0.0.1:{mirrorPort}"), ct);
        using var proxy = new HttpProxyServer(ruleGate: new ProxyRuleGate(store));
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var clientStream = client.GetStream();
        var request = $"GET http://127.0.0.1:{originalPort}/hello HTTP/1.1\r\nHost: 127.0.0.1:{originalPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);
        var responseText = Encoding.ASCII.GetString(await ReadToEndAsync(clientStream, ct));

        // 连接改到镜像端，但请求字节保持原样（仍是原 Host），由镜像决定如何响应。
        var seen = await mirrorTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains($"Host: 127.0.0.1:{originalPort}", seen, StringComparison.Ordinal);
        Assert.Contains("200 OK", responseText, StringComparison.Ordinal);
        Assert.EndsWith("ok", responseText, StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task HttpForward_BreakpointAbortReturnsForbidden()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(BreakpointRule(RulePhase.Request, string.Empty), ct);
        var breakpoints = new BreakpointManager();
        using var proxy = new HttpProxyServer(ruleGate: new ProxyRuleGate(store), breakpoints: breakpoints);
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var clientStream = client.GetStream();
        var request = $"GET http://127.0.0.1:{upstreamPort}/api/orders HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);

        // 等代理真的挂起，再中止：中止必须回 403 且不建立上游连接。
        BreakpointSession? session = null;
        for (var attempt = 0; attempt < 100 && session is null; attempt++)
        {
            session = breakpoints.Active.Count > 0 ? breakpoints.Active[0] : null;
            if (session is null)
            {
                await Task.Delay(50, ct);
            }
        }

        Assert.NotNull(session);
        await breakpoints.AbortAsync(session!.PauseId, ct);
        var responseText = Encoding.ASCII.GetString(await ReadToEndAsync(clientStream, ct));
        Assert.Contains("403", responseText, StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public void ApplyBreakpointEdit_RewritesMethodAndHeadersButIgnoresBody()
    {
        var head = Encoding.ASCII.GetBytes(
            "GET http://api.test/orders?page=1 HTTP/1.1\r\nHost: api.test\r\nX-Trace: 1\r\n\r\n");
        var request = ProxyRewriteBridge.ParseRequest(head);
        Assert.NotNull(request);
        var tail = "{\"a\":1}"u8.ToArray();
        var warnings = new List<string>();

        var edited = ProxyRewriteBridge.ApplyBreakpointEdit(
            request!,
            tail,
            new BreakpointEdit(Method: "POST", Url: "http://api.test/orders?page=2", Headers: "Host: api.test\nX-Trace: 2", Body: "{\"a\":2}"),
            warnings.Add);

        Assert.NotNull(edited);
        var text = Encoding.ASCII.GetString(edited!);
        Assert.StartsWith("POST /orders?page=2 HTTP/1.1\r\n", text, StringComparison.Ordinal);
        Assert.Contains("X-Trace: 2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("X-Trace: 1", text, StringComparison.Ordinal);
        // 已读正文前缀原样保留，正文修改被忽略并留告警。
        Assert.EndsWith("{\"a\":1}", text, StringComparison.Ordinal);
        Assert.Contains(warnings, reason => reason.Contains("正文", StringComparison.Ordinal));

        // 解密后的 origin-form 请求行按 CONNECT 主机补全；同主机改路径生效（默认端口可比）。
        var decrypted = ProxyRewriteBridge.ParseRequest(
            "GET /orders?page=1 HTTP/1.1\r\nHost: api.test\r\n\r\n"u8.ToArray(),
            "api.test",
            Uri.UriSchemeHttps);
        Assert.NotNull(decrypted);
        var rewritten = ProxyRewriteBridge.ApplyBreakpointEdit(
            decrypted!,
            ReadOnlyMemory<byte>.Empty,
            new BreakpointEdit(Url: "https://api.test/orders?page=3"),
            warnings.Add);
        Assert.NotNull(rewritten);
        Assert.StartsWith("GET /orders?page=3 HTTP/1.1\r\n", Encoding.ASCII.GetString(rewritten!), StringComparison.Ordinal);

        // 跨主机改 URL 不支持（连接已建立），整条修改被忽略。
        var crossHost = ProxyRewriteBridge.ApplyBreakpointEdit(
            request!,
            tail,
            new BreakpointEdit(Url: "http://other.test/orders"),
            warnings.Add);
        Assert.Null(crossHost);
        Assert.Contains(warnings, reason => reason.Contains("主机", StringComparison.Ordinal));
    }

    private static HttpExchangeContext Context(string scheme, string host, string path = "/") => new(
        null,
        null,
        null,
        new HttpRequestData(
            "GET",
            scheme,
            host,
            path,
            string.Empty,
            "HTTP/1.1",
            new HttpHeaders(),
            BodyPayload.Empty,
            DateTimeOffset.UtcNow));

    private static RuleDefinition RedirectRule(string protocol, string from, string to) => new()
    {
        Id = Guid.NewGuid(),
        Name = $"重定向 {from} → {to}",
        Enabled = true,
        Priority = 10,
        Scope = RuleScope.AppPlane,
        Phase = RulePhase.Both,
        Actions =
        [
            new ActionDescriptor(
                "redirect",
                JsonSerializer.SerializeToElement(new { protocol, from, to })),
        ],
    };

    private static RuleDefinition BreakpointRule(RulePhase phase, string pathRegex) => new()
    {
        Id = Guid.NewGuid(),
        Name = "断点",
        Enabled = true,
        Priority = 10,
        Scope = RuleScope.AppPlane,
        Phase = phase,
        Condition = string.IsNullOrEmpty(pathRegex) ? new RuleCondition() : new RuleCondition { PathRegex = pathRegex },
        Actions = [new ActionDescriptor("breakpoint", JsonSerializer.SerializeToElement(new { }))],
    };

    [Fact]
    public async Task Mitm_HttpsBreakpointAbortReturns403AndForwardsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = await MitmHarness.StartAsync(replyOnRequest: false, ct);
        var breakpoints = new BreakpointManager();
        using var proxy = new HttpProxyServer(
            certificates: harness.Ca,
            ruleGate: new ProxyRuleGate(await MitmHarness.StoreWithBreakpointAsync(ct)),
            breakpoints: breakpoints);
        await proxy.StartAsync(MitmHarness.Options, ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        using var clientTls = await harness.ConnectClientTlsAsync(client, ct);
        await clientTls.WriteAsync(
            "GET /secret HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
        await clientTls.FlushAsync(ct);

        var session = await WaitForBreakpointAsync(breakpoints, ct);
        await breakpoints.AbortAsync(session.PauseId, ct);

        var response = Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, ct));
        Assert.Contains("403", response, StringComparison.Ordinal);
        Assert.Equal(0, await harness.ReceivedBytes.WaitAsync(TimeSpan.FromSeconds(10), ct));
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Mitm_HttpsBreakpointResumeWithEditRewritesRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = await MitmHarness.StartAsync(replyOnRequest: true, ct);
        var breakpoints = new BreakpointManager();
        using var proxy = new HttpProxyServer(
            certificates: harness.Ca,
            ruleGate: new ProxyRuleGate(await MitmHarness.StoreWithBreakpointAsync(ct)),
            breakpoints: breakpoints);
        await proxy.StartAsync(MitmHarness.Options, ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        using var clientTls = await harness.ConnectClientTlsAsync(client, ct);
        await clientTls.WriteAsync(
            "GET /secret HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
        await clientTls.FlushAsync(ct);

        var session = await WaitForBreakpointAsync(breakpoints, ct);
        await breakpoints.ResumeAsync(session.PauseId, new BreakpointEdit(Method: "POST"), ct);

        var response = Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, ct));
        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        Assert.Contains("POST /secret", await harness.ReceivedRequest.WaitAsync(TimeSpan.FromSeconds(10), ct), StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task GatedRelay_FramesPipelinedRequestsAndKeepsBodiesIntact()
    {
        var ct = TestContext.Current.CancellationToken;
        const string first = "POST /a HTTP/1.1\r\nHost: api.test\r\nContent-Length: 5\r\n\r\nhello";
        const string second = "POST /b HTTP/1.1\r\nHost: api.test\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nworld\r\n0\r\n\r\n";
        const string third = "GET /c HTTP/1.1\r\nHost: api.test\r\n\r\n";
        using var client = new MemoryStream(Encoding.ASCII.GetBytes(first + second + third));
        var upstream = new SinkStream();
        var heads = new List<string>();

        await Http11GatedRelay.RelayAsync(
            client,
            upstream,
            sink: null,
            connectionId: 1,
            idleTimeout: TimeSpan.FromSeconds(5),
            prelude: ReadOnlyMemory<byte>.Empty,
            (head, _) =>
            {
                var text = Encoding.ASCII.GetString(head.Span);
                heads.Add(text.Split("\r\n")[0]);
                return ValueTask.FromResult(text.StartsWith("POST /b ", StringComparison.Ordinal)
                    ? new Http11GateOutcome(false, Encoding.ASCII.GetBytes(text.Replace("POST /b ", "POST /b2 ", StringComparison.Ordinal)))
                    : Http11GateOutcome.Continue);
            },
            rejectAsync: (_, _) => Task.CompletedTask,
            onSinkError: null,
            ct);

        Assert.Equal(["POST /a HTTP/1.1", "POST /b HTTP/1.1", "GET /c HTTP/1.1"], heads);
        var written = Encoding.ASCII.GetString(upstream.Written);
        Assert.True(written.Contains("POST /b2 HTTP/1.1", StringComparison.Ordinal), written);
        Assert.Contains("Content-Length: 5\r\n\r\nhello", written, StringComparison.Ordinal);
        // 块体按分块长度搬完，块内数据不会被误当成下一个请求头。
        Assert.True(written.Contains("Transfer-Encoding: chunked\r\n\r\n5\r\nworld\r\n0\r\n\r\n", StringComparison.Ordinal), written.Replace("\r", "<CR>").Replace("\n", "<LF>"));
        Assert.Contains("GET /c HTTP/1.1", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mitm_KeepAliveSecondRequestPausesAtBreakpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var link = timeout.Token;

        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-keepalive-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens KeepAlive Test CA"));
        await ca.EnsureRootAsync(link);
        using var cert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
        var requests = new ConcurrentQueue<string>();
        var serving = Task.Run(async () =>
        {
            using var accepted = await upstream.AcceptTcpClientAsync(link);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, link);
            var buffer = new byte[4096];
            var pending = new StringBuilder();
            while (true)
            {
                var read = await tls.ReadAsync(buffer, link);
                if (read == 0)
                {
                    break;
                }

                pending.Append(Encoding.ASCII.GetString(buffer, 0, read));
                while (true)
                {
                    var text = pending.ToString();
                    var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (end < 0)
                    {
                        break;
                    }

                    requests.Enqueue(text[..(end + 4)]);
                    pending.Remove(0, end + 4);
                    await tls.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok"u8.ToArray(), link);
                    await tls.FlushAsync(link);
                }
            }
        }, link);

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(BreakpointRule(RulePhase.Request, "^/second"), link);
        var breakpoints = new BreakpointManager();
        using var proxy = new HttpProxyServer(
            certificates: ca,
            ruleGate: new ProxyRuleGate(store),
            breakpoints: breakpoints);
        await proxy.StartAsync(MitmHarness.Options, link);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, link);
        using var clientTls = await MitmHarness.ConnectClientTlsAsync(client, upstreamPort, link);

        await clientTls.WriteAsync("GET /first HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray(), link);
        await clientTls.FlushAsync(link);
        Assert.Contains("200 OK", await ReadUntilAsync(clientTls, "ok", link), StringComparison.Ordinal);
        Assert.Single(requests);

        // keep-alive 上的第二个请求：按请求分帧后仍会被断点暂停。
        await clientTls.WriteAsync("GET /second HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray(), link);
        await clientTls.FlushAsync(link);
        var session = await WaitForBreakpointAsync(breakpoints, link);
        Assert.Contains("/second", session.Summary, StringComparison.Ordinal);
        await breakpoints.AbortAsync(session.PauseId, link);

        Assert.Contains("403", Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, link)), StringComparison.Ordinal);
        // 中止后第二个请求没有写往上游。
        Assert.Single(requests);
        await proxy.StopAsync(link);
        await serving.WaitAsync(link);
    }

    private static async Task<string> ReadUntilAsync(Stream stream, string marker, CancellationToken ct)
    {
        var buffer = new byte[1024];
        var accumulated = new StringBuilder();
        while (!accumulated.ToString().Contains(marker, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0)
            {
                break;
            }

            accumulated.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        return accumulated.ToString();
    }

    /// <summary>只收写入（响应方向读完即结束）的上游流替身，避免与转发的读位置互相干扰。</summary>
    private sealed class SinkStream : Stream
    {
        private readonly MemoryStream _written = new();

        public byte[] Written => _written.ToArray();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _written.Flush();

        public override int Read(byte[] buffer, int offset, int count) => 0;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _written.Write(buffer, offset, count);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(0);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.CompletedTask;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _written.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<BreakpointSession> WaitForBreakpointAsync(BreakpointManager breakpoints, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (breakpoints.Active.Count > 0)
            {
                return breakpoints.Active[0];
            }

            await Task.Delay(50, ct);
        }

        throw new InvalidOperationException("10 秒内没有等到断点暂停");
    }

    /// <summary>MITM 测试夹具：临时 CA + 回环上游 TLS 服务（可选是否对请求回 200）。</summary>
    private sealed class MitmHarness : IDisposable
    {
        private readonly TcpListener _upstream;
        private readonly X509Certificate2 _upstreamCert;

        private MitmHarness(CertificateAuthority ca, X509Certificate2 cert, TcpListener upstream, Task<int> receivedBytes, Task<string> receivedRequest)
        {
            Ca = ca;
            _upstreamCert = cert;
            _upstream = upstream;
            ReceivedBytes = receivedBytes;
            ReceivedRequest = receivedRequest;
        }

        public CertificateAuthority Ca { get; }

        public Task<int> ReceivedBytes { get; }

        public Task<string> ReceivedRequest { get; }

        public static ProxyOptions Options => new()
        {
            ListenAddress = "127.0.0.1",
            Port = 0,
            EnableHttpsInterception = true,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            IdleTimeout = TimeSpan.FromSeconds(5),
        };

        public static async Task<MitmHarness> StartAsync(bool replyOnRequest, CancellationToken ct)
        {
            var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-breakpoint-mitm-{Guid.NewGuid():N}");
            var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens Breakpoint MITM Test CA"));
            await ca.EnsureRootAsync(ct);
            var cert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));
            var upstream = new TcpListener(IPAddress.Loopback, 0);
            upstream.Start();
            var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
            var receivedRequest = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var receivedBytes = Task.Run(async () =>
            {
                using var accepted = await upstream.AcceptTcpClientAsync(ct);
                using var tls = new SslStream(accepted.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, ct);
                using var head = new MemoryStream();
                var chunk = new byte[4096];
                var total = 0;
                while (true)
                {
                    var read = await tls.ReadAsync(chunk, ct);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                    if (Encoding.ASCII.GetString(chunk, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        head.Write(chunk, 0, read);
                        receivedRequest.TrySetResult(Encoding.ASCII.GetString(head.ToArray()));
                        if (replyOnRequest)
                        {
                            await tls.WriteAsync(
                                "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), ct);
                            await tls.FlushAsync(ct);
                        }
                    }
                }

                return total;
            }, ct);

            return new MitmHarness(ca, cert, upstream, receivedBytes, receivedRequest.Task);
        }

        public static async Task<InMemoryRuleStore> StoreWithBreakpointAsync(CancellationToken ct)
        {
            var store = new InMemoryRuleStore();
            await store.UpsertAsync(BreakpointRule(RulePhase.Request, string.Empty), ct);
            return store;
        }

        public async Task<SslStream> ConnectClientTlsAsync(TcpClient client, CancellationToken ct) =>
            await ConnectClientTlsAsync(client, ((IPEndPoint)_upstream.LocalEndpoint).Port, ct);

        public static async Task<SslStream> ConnectClientTlsAsync(TcpClient client, int upstreamPort, CancellationToken ct)
        {
            var raw = client.GetStream();
            var connect = $"CONNECT {IPAddress.Loopback}:{upstreamPort} HTTP/1.1\r\nHost: {IPAddress.Loopback}\r\n\r\n";
            await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
            await raw.FlushAsync(ct);
            var buffer = new byte[1024];
            var filled = 0;
            while (!Encoding.ASCII.GetString(buffer, 0, filled).Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var read = await raw.ReadAsync(buffer.AsMemory(filled), ct);
                if (read == 0)
                {
                    break;
                }

                filled += read;
            }

#pragma warning disable CA5359 // 测试客户端只需确认代理完成签发与握手，信任链由 CA 单测覆盖。
            var tls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1" }, ct);
            return tls;
        }

        public void Dispose()
        {
            _upstream.Stop();
            _upstreamCert.Dispose();
            Ca.Dispose();
        }
    }

    private static async Task<byte[]> ReadToEndAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            buffer.Write(chunk, 0, read);
        }
    }
}
