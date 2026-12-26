namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Proxy;
using NetLens.Modules.Rules;
using NetLens.Services.Proxy;
using NetLens.Services.Replay;
using NetLens.Services.Rules;
using Xunit;

/// <summary><see cref="CertificateAuthority"/> 与代理模块基础行为：根证书持久化、主机证书 SAN、系统代理未实现提示。</summary>
public sealed class CertificateAuthorityTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public CertificateAuthorityTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public async Task EnsureRoot_PersistsPfxAndReloadsSameThumbprint()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(_workspace, "ca");
        var options = new CaOptions(StoreDir: storeDir, CommonName: "NetLens Test CA", RootValidYears: 2);
        string thumbprint;
        string pem;
        using (var first = new CertificateAuthority(options))
        {
            var root = await first.EnsureRootAsync(ct);
            Assert.True(root.HasPrivateKey);
            Assert.Contains("NetLens Test CA", root.Subject, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(storeDir, "root.pfx")));
            thumbprint = root.Thumbprint;
            pem = first.ExportRootPem();
            Assert.Contains("-----BEGIN CERTIFICATE-----", pem, StringComparison.Ordinal);
            Assert.DoesNotContain("PRIVATE KEY", pem, StringComparison.Ordinal);
        }

        using var second = new CertificateAuthority(options);
        var reloaded = await second.EnsureRootAsync(ct);
        Assert.Equal(thumbprint, reloaded.Thumbprint);
        Assert.Equal(pem, second.ExportRootPem());
    }

    [Fact]
    public async Task IssueHostCertificate_ContainsSanAndServerAuthEku()
    {
        var ct = TestContext.Current.CancellationToken;
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca"), CommonName: "NetLens Test CA"));
        var root = await ca.EnsureRootAsync(ct);
        var notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
        var notAfter = DateTimeOffset.UtcNow.AddDays(30);

        using var dnsCert = ca.IssueHostCertificate("example.test", notBefore, notAfter);
        Assert.True(dnsCert.HasPrivateKey);
        Assert.NotEqual(root.Thumbprint, dnsCert.Thumbprint);
        var dnsSan = dnsCert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains("example.test", dnsSan.EnumerateDnsNames(), StringComparer.OrdinalIgnoreCase);
        Assert.Contains(
            dnsCert.Extensions,
            extension => extension.Oid?.Value == "2.5.29.37");

        using var ipCert = ca.IssueHostCertificate("127.0.0.1", notBefore, notAfter);
        var ipSan = ipCert.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Contains(IPAddress.Loopback, ipSan.EnumerateIPAddresses());
    }

    [Fact]
    public void ValidateArguments_RejectsInvalidInput()
    {
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca")));
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(() => ca.IssueHostCertificate(" ", now, now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => ca.IssueHostCertificate("example.test", now, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CertificateAuthority(new CaOptions(StoreDir: _workspace, RootValidYears: 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CertificateAuthority(new CaOptions(StoreDir: _workspace, HostCertValidDays: 0)));
    }

    [Fact]
    public async Task UnsupportedSystemProxy_ReturnsStructuredUnsupportedError()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = new UnsupportedSystemProxy();

        var state = await Assert.ThrowsAsync<NetLensException>(() => proxy.GetStateAsync(ct));
        Assert.Equal(ErrorKind.Unsupported, state.Error.Kind);
        Assert.Equal("proxy.system_proxy_unsupported", state.Code);

        var enable = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.EnableAsync(new SystemProxySettings("127.0.0.1", 8888), ct));
        Assert.Equal(ErrorKind.Unsupported, enable.Error.Kind);
        Assert.Equal("proxy.system_proxy_unsupported", enable.Code);

        var restore = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.RestoreAsync(new SystemProxySnapshot(null, false, DateTimeOffset.UtcNow), ct));
        Assert.Equal(ErrorKind.Unsupported, restore.Error.Kind);
    }
}

/// <summary><see cref="WinInetProxyValue"/> 纯函数：注册表 ProxyServer/ProxyOverride 取值的格式化与解析。</summary>
public sealed class WinInetProxyValueTests
{
    [Fact]
    public void FormatAndParse_RoundTripsHostPortAndBypass()
    {
        var settings = new SystemProxySettings("127.0.0.1", 8888, "*.local;10.*", BypassLocal: true);

        var server = WinInetProxyValue.FormatServer(settings.Host, settings.Port);
        var proxyOverride = WinInetProxyValue.FormatOverride(settings);

        Assert.Equal("127.0.0.1:8888", server);
        Assert.Equal("*.local;10.*;<local>", proxyOverride);
        Assert.True(WinInetProxyValue.TryParseServer(server, proxyOverride, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal("127.0.0.1", parsed.Host);
        Assert.Equal(8888, parsed.Port);
        Assert.Equal("*.local;10.*", parsed.BypassList);
        Assert.True(parsed.BypassLocal);
    }

    [Fact]
    public void TryParseServer_PerProtocolValuePrefersHttpEntry()
    {
        Assert.True(WinInetProxyValue.TryParseServer("http=127.0.0.1:8888;https=127.0.0.1:8888", null, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(8888, parsed.Port);
        Assert.False(parsed.BypassLocal);
    }

    [Fact]
    public void TryParseServer_RejectsMalformedValues()
    {
        Assert.False(WinInetProxyValue.TryParseServer(null, null, out _));
        Assert.False(WinInetProxyValue.TryParseServer("socks=127.0.0.1:1080", null, out _));
        Assert.False(WinInetProxyValue.TryParseServer("127.0.0.1", null, out _));
        Assert.False(WinInetProxyValue.TryParseServer("127.0.0.1:0", null, out _));
        Assert.Null(WinInetProxyValue.FormatOverride(new SystemProxySettings("127.0.0.1", 8888, null, BypassLocal: false)));
    }
}

/// <summary><see cref="HttpProxyServer"/> 本机回环行为：HTTP 转发、CONNECT 隧道透传、错误响应与启动校验。</summary>
public sealed class HttpProxyServerTests
{
    [Fact]
    public async Task HttpForward_RelaysRequestAndResponseAndReportsWarning()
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
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), ct);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    break;
                }
            }

            var seen = Encoding.ASCII.GetString(buffer, 0, total);
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello");
            await stream.WriteAsync(response, ct);
            await stream.FlushAsync(ct);
            return seen;
        }, ct);

        using var proxy = new HttpProxyServer();
        var connections = 0;
        proxy.ClientConnected += _ => Interlocked.Increment(ref connections);
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);
        var status = proxy.Snapshot();
        Assert.True(status.Running);
        Assert.InRange(status.Port, 1, 65535);
        Assert.False(status.TlsInterceptionEnabled);
        Assert.Contains("HTTPS 解密（MITM）不可用", status.Warning ?? string.Empty, StringComparison.Ordinal);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, status.Port, ct);
        var clientStream = client.GetStream();
        var request = $"GET http://127.0.0.1:{upstreamPort}/hello HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);
        var responseText = Encoding.ASCII.GetString(await ReadToEndAsync(clientStream, ct));

        Assert.Contains("200 OK", responseText, StringComparison.Ordinal);
        Assert.Contains("hello", responseText, StringComparison.Ordinal);
        var seenRequest = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains($"GET http://127.0.0.1:{upstreamPort}/hello HTTP/1.1", seenRequest, StringComparison.Ordinal);
        Assert.True(Volatile.Read(ref connections) >= 1);
        Assert.True(proxy.Snapshot().AcceptedConnections >= 1);

        await proxy.StopAsync(ct);
        Assert.Equal(ProxyState.Stopped, proxy.State);
        Assert.False(proxy.Snapshot().Running);
    }

    [Fact]
    public async Task HttpForward_AppliesResponseRewriteRuleBeforeSendingDownstream()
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
            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
            await stream.WriteAsync(response, ct);
            await stream.FlushAsync(ct);
        }, ct);

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(
            new RuleDefinition
            {
                Id = Guid.NewGuid(),
                Name = "响应加标记头",
                Enabled = true,
                Priority = 10,
                Scope = RuleScope.AppPlane,
                Phase = RulePhase.Response,
                Actions =
                [
                    new ActionDescriptor(
                        "rewrite-response",
                        JsonSerializer.SerializeToElement(new { headers = new Dictionary<string, string> { ["X-NetLens-Rewritten"] = "1" } })),
                ],
            },
            ct);

        using var proxy = new HttpProxyServer(rewrite: new RewriteEngine(store));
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
        var request = $"GET http://127.0.0.1:{upstreamPort}/hello HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);
        var responseText = Encoding.ASCII.GetString(await ReadToEndAsync(clientStream, ct));

        await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("200 OK", responseText, StringComparison.Ordinal);
        Assert.Contains("X-NetLens-Rewritten: 1", responseText, StringComparison.Ordinal);
        // 响应头改写后正文与长度必须保持原样，否则下游会解析错乱。
        Assert.EndsWith("ok", responseText, StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task HttpForward_ServesMockResponseWithoutTouchingUpstream()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(
            new RuleDefinition
            {
                Id = Guid.NewGuid(),
                Name = "回复器",
                Enabled = true,
                Priority = 10,
                Scope = RuleScope.AppPlane,
                Phase = RulePhase.Request,
                Condition = new RuleCondition { PathRegex = "/mock" },
                Actions =
                [
                    new ActionDescriptor(
                        "mock-response",
                        JsonSerializer.SerializeToElement(new { statusCode = 201, body = "已由本地规则回包" })),
                ],
            },
            ct);

        using var proxy = new HttpProxyServer(blocker: new RuleRequestBlocker(store));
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
        var request = $"GET http://127.0.0.1:{upstreamPort}/mock HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);
        var responseText = Encoding.UTF8.GetString(await ReadToEndAsync(clientStream, ct));

        await proxy.StopAsync(ct);
        Assert.Contains("201", responseText, StringComparison.Ordinal);
        Assert.Contains("已由本地规则回包", responseText, StringComparison.Ordinal);
        // 命中直接回包时不应建立上游连接。
        using var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var acceptTask = upstream.AcceptTcpClientAsync(acceptCts.Token).AsTask();
        var accepted = await Task.WhenAny(acceptTask, Task.Delay(TimeSpan.FromMilliseconds(300), ct)) == acceptTask;
        await acceptCts.CancelAsync();
        Assert.False(accepted);
    }

    [Fact]
    public async Task RequestBlocker_IgnoresDisabledResponsePhaseAndUnmatchedRules()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var blocker = new RuleRequestBlocker(store);
        var request = new HttpRequestData("GET", "http", "example.com", "/mock", string.Empty, "HTTP/1.1", new HttpHeaders(), BodyPayload.Empty, DateTimeOffset.UnixEpoch);
        var context = new HttpExchangeContext(null, null, null, request, null);

        // 条件不命中。
        await store.UpsertAsync(BlockRule("/other", enabled: true, RulePhase.Request), ct);
        Assert.Null(await blocker.EvaluateAsync(context, ct));

        // 停用时不生效。
        await store.UpsertAsync(BlockRule("/mock", enabled: false, RulePhase.Request), ct);
        Assert.Null(await blocker.EvaluateAsync(context, ct));

        // 仅响应阶段的规则不参与请求回包。
        await store.UpsertAsync(BlockRule("/mock", enabled: true, RulePhase.Response), ct);
        Assert.Null(await blocker.EvaluateAsync(context, ct));

        // 启用 + 请求阶段 + 命中 → 直接回包。
        await store.UpsertAsync(BlockRule("/mock", enabled: true, RulePhase.Request), ct);
        var response = await blocker.EvaluateAsync(context, ct);
        Assert.NotNull(response);
        Assert.Equal(200, response.StatusCode);
        Assert.True(response.Body.RawLength > 0);

        static RuleDefinition BlockRule(string path, bool enabled, RulePhase phase) => new()
        {
            Id = Guid.NewGuid(),
            Name = "回复器",
            Enabled = enabled,
            Priority = 10,
            Scope = RuleScope.AppPlane,
            Phase = phase,
            Condition = new RuleCondition { PathRegex = path },
            Actions = [new ActionDescriptor("mock-response", JsonSerializer.SerializeToElement(new { body = "ok" }))],
        };
    }

    [Fact]
    public async Task HttpForward_AppliesRewriteRuleBeforeSendingUpstream()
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
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), ct);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    break;
                }
            }

            var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
            await stream.WriteAsync(response, ct);
            await stream.FlushAsync(ct);
            return Encoding.ASCII.GetString(buffer, 0, total);
        }, ct);

        var store = new InMemoryRuleStore();
        await store.UpsertAsync(
            new RuleDefinition
            {
                Id = Guid.NewGuid(),
                Name = "改成 POST /rewritten",
                Enabled = true,
                Priority = 10,
                Scope = RuleScope.AppPlane,
                Phase = RulePhase.Request,
                Actions =
                [
                    new ActionDescriptor(
                        "rewrite-request",
                        JsonSerializer.SerializeToElement(new { method = "POST", url = "/rewritten?x=1" })),
                ],
            },
            ct);

        using var proxy = new HttpProxyServer(rewrite: new RewriteEngine(store));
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
        var request = $"GET http://127.0.0.1:{upstreamPort}/hello HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await clientStream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await clientStream.FlushAsync(ct);
        var responseText = Encoding.ASCII.GetString(await ReadToEndAsync(clientStream, ct));

        Assert.Contains("200 OK", responseText, StringComparison.Ordinal);
        var seen = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("POST /rewritten?x=1 HTTP/1.1", seen, StringComparison.Ordinal);
        Assert.Contains($"Host: 127.0.0.1:{upstreamPort}", seen, StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Connect_TunnelsRawBytesWithoutTlsInterception()
    {
        var ct = TestContext.Current.CancellationToken;
        using var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        var echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
        var echoTask = Task.Run(async () =>
        {
            using var accepted = await echoListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[1024];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, ct);
                if (read == 0)
                {
                    break;
                }

                await stream.WriteAsync(buffer.AsMemory(0, read), ct);
                await stream.FlushAsync(ct);
            }
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0, EnableHttpsInterception = true, IdleTimeout = TimeSpan.FromSeconds(5) },
            ct);
        var port = proxy.Snapshot().Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct);
        var stream = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{echoPort} HTTP/1.1\r\nHost: 127.0.0.1:{echoPort}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await stream.FlushAsync(ct);
        var header = await ReadUntilAsync(stream, "\r\n\r\n"u8.ToArray(), ct);
        Assert.StartsWith("HTTP/1.1 200 Connection Established", Encoding.ASCII.GetString(header), StringComparison.Ordinal);

        var tunnel = Encoding.ASCII.GetBytes("ping-through-tunnel");
        await stream.WriteAsync(tunnel, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[tunnel.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(tunnel, echoed);
        Assert.False(proxy.Snapshot().TlsInterceptionEnabled);
        client.Dispose();
        await proxy.StopAsync(ct);
        await echoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task InvalidRequests_Return400_405_And502()
    {
        var ct = TestContext.Current.CancellationToken;
        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0, ConnectTimeout = TimeSpan.FromMilliseconds(500), IdleTimeout = TimeSpan.FromSeconds(5) },
            ct);
        var port = proxy.Snapshot().Port;

        var bad = await SendThroughProxyAsync(port, "BAD\r\n\r\n", ct);
        Assert.Contains("400 Bad Request", bad, StringComparison.Ordinal);

        var method = await SendThroughProxyAsync(port, "BREW / HTTP/1.1\r\nHost: x\r\n\r\n", ct);
        Assert.Contains("405 Method Not Allowed", method, StringComparison.Ordinal);

        int deadPort;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            deadPort = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
        }

        var dead = await SendThroughProxyAsync(
            port,
            $"GET http://127.0.0.1:{deadPort}/x HTTP/1.1\r\nHost: 127.0.0.1:{deadPort}\r\n\r\n",
            ct);
        Assert.Contains("502 Bad Gateway", dead, StringComparison.Ordinal);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Start_ValidatesOptionsAndRejectsDoubleStart()
    {
        var ct = TestContext.Current.CancellationToken;
        using var proxy = new HttpProxyServer();
        var badPort = await Assert.ThrowsAsync<NetLensException>(() => proxy.StartAsync(new ProxyOptions { Port = 70000 }, ct));
        Assert.Equal("proxy.invalid_port", badPort.Code);

        var noProtocol = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.StartAsync(new ProxyOptions { Port = 0, Protocols = ProxyProtocols.None }, ct));
        Assert.Equal(ErrorKind.Unsupported, noProtocol.Error.Kind);
        Assert.Equal("proxy.protocols_unsupported", noProtocol.Code);

        var badUpstream = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.StartAsync(new ProxyOptions { Port = 0, UpstreamProxy = "ftp://127.0.0.1:1080" }, ct));
        Assert.Equal("proxy.invalid_upstream", badUpstream.Code);

        var badAddress = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.StartAsync(new ProxyOptions { ListenAddress = "not-an-ip", Port = 0 }, ct));
        Assert.Equal("proxy.invalid_listen_address", badAddress.Code);

        await proxy.StartAsync(new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0 }, ct);
        var again = await Assert.ThrowsAsync<NetLensException>(() =>
            proxy.StartAsync(new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0 }, ct));
        Assert.Equal("proxy.already_running", again.Code);
        await proxy.StopAsync(ct);

        // 第二次停止为空操作。
        await proxy.StopAsync(ct);
        Assert.Equal(ProxyState.Stopped, proxy.State);
    }

    [Fact]
    public void ShouldIntercept_RespectsSwitchesAndHostRules()
    {
        var enabled = new ProxyOptions { EnableHttpsInterception = true };
        Assert.True(MitmTlsAuthenticator.ShouldIntercept("example.test", enabled));
        Assert.False(MitmTlsAuthenticator.ShouldIntercept("example.test", enabled with { EnableHttpsInterception = false }));
        Assert.True(MitmTlsAuthenticator.ShouldIntercept("api.example.test", enabled with { InterceptHosts = ["*.example.test"] }));
        Assert.False(MitmTlsAuthenticator.ShouldIntercept("example.test", enabled with { InterceptHosts = ["*.example.test"] }));
        Assert.False(MitmTlsAuthenticator.ShouldIntercept("example.test", enabled with { BypassHosts = ["example.test"] }));
        Assert.True(MitmTlsAuthenticator.HostMatches("a.b.example.test", "*"));
        Assert.False(MitmTlsAuthenticator.HostMatches("example.test", "*.example.test"));
    }

    [Fact]
    public async Task Mitm_DecryptsConnectAndRelaysPlaintext()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-mitm-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens MITM Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate(
            "127.0.0.1",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(30));

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions { ServerCertificate = upstreamCert },
                ct);
            var buffer = new byte[4096];
            var read = await tls.ReadAsync(buffer, ct);
            var request = Encoding.ASCII.GetString(buffer, 0, read);
            await tls.WriteAsync(
                Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello"),
                ct);
            await tls.FlushAsync(ct);
            return request;
        }, ct);

        using var proxy = new HttpProxyServer(certificates: ca);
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
        var status = proxy.Snapshot();
        Assert.True(status.TlsInterceptionEnabled);
        Assert.Null(status.Warning);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, status.Port, ct);
        var raw = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await raw.FlushAsync(ct);
        var header = Encoding.ASCII.GetString(await ReadUntilAsync(raw, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", header, StringComparison.Ordinal);

#pragma warning disable CA5359 // 测试客户端只需确认代理完成了证书签发与握手，信任链由 CA 单测覆盖。
        using var clientTls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        await clientTls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1" }, ct);
        await clientTls.WriteAsync(
            Encoding.ASCII.GetBytes("GET /secure HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
            ct);
        await clientTls.FlushAsync(ct);
        var response = Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, ct));

        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        Assert.Contains("hello", response, StringComparison.Ordinal);
        var seen = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("GET /secure HTTP/1.1", seen, StringComparison.Ordinal);

        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Connect_BypassedHostStillTunnelsRawBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        var echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
        var echoTask = Task.Run(async () =>
        {
            using var accepted = await echoListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(buffer.AsMemory(0, read), ct);
            await stream.FlushAsync(ct);
        }, ct);

        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-bypass-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens MITM Test CA"));
        using var proxy = new HttpProxyServer(certificates: ca);
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                EnableHttpsInterception = true,
                BypassHosts = ["127.0.0.1"],
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);
        Assert.True(proxy.Snapshot().TlsInterceptionEnabled);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{echoPort} HTTP/1.1\r\nHost: 127.0.0.1:{echoPort}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await stream.FlushAsync(ct);
        var header = Encoding.ASCII.GetString(await ReadUntilAsync(stream, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", header, StringComparison.Ordinal);

        var payload = Encoding.ASCII.GetBytes("bypass-raw");
        await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[payload.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(payload, echoed);
        client.Dispose();
        await proxy.StopAsync(ct);
        await echoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task Connect_ClientHandshakeFailure_FallsBackToRawTunnel()
    {
        var ct = TestContext.Current.CancellationToken;
        var garbage = Encoding.ASCII.GetBytes("NOT-A-TLS-HANDSHAKE");

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var seen = new List<byte>();
            var buffer = new byte[1024];
            while (seen.Count < garbage.Length)
            {
                var read = await stream.ReadAsync(buffer, ct);
                if (read == 0)
                {
                    break;
                }

                seen.AddRange(buffer.AsSpan(0, read).ToArray());
            }

            await stream.WriteAsync("pong"u8.ToArray(), ct);
            await stream.FlushAsync(ct);
            return seen.ToArray();
        }, ct);

        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-passthrough-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens MITM Test CA"));
        using var proxy = new HttpProxyServer(certificates: ca);
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                EnableHttpsInterception = true,
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);
        Assert.True(proxy.Snapshot().TlsInterceptionEnabled);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await stream.FlushAsync(ct);
        var header = Encoding.ASCII.GetString(await ReadUntilAsync(stream, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", header, StringComparison.Ordinal);

        // 非 TLS 字节：代理侧握手必然失败，此时应回放已读字节并退回原始隧道，而不是直接断连。
        await stream.WriteAsync(garbage, ct);
        await stream.FlushAsync(ct);

        var received = new List<byte>();
        var chunk = new byte[256];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                while (true)
                {
                    var read = await stream.ReadAsync(chunk, readCts.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    received.AddRange(chunk.AsSpan(0, read).ToArray());
                    if (Encoding.ASCII.GetString(received.ToArray()).Contains("pong", StringComparison.Ordinal))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 读超时由下面的断言报告。
            }
        }

        Assert.Contains("pong", Encoding.ASCII.GetString(received.ToArray()), StringComparison.Ordinal);
        Assert.Equal(garbage, await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct));
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Socks5_Connect_TunnelsRawBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        var echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
        var echoTask = Task.Run(async () =>
        {
            using var accepted = await echoListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(buffer.AsMemory(0, read), ct);
            await stream.FlushAsync(ct);
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        var code = await Socks5ConnectAsync(stream, "127.0.0.1", echoPort, ct);
        Assert.Equal((byte)0x00, code);

        var payload = Encoding.ASCII.GetBytes("socks-raw");
        await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[payload.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(payload, echoed);
        client.Dispose();
        await proxy.StopAsync(ct);
        await echoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task Socks5_UnsupportedCommand_RepliesNotSupported()
    {
        var ct = TestContext.Current.CancellationToken;
        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, ct);
        await stream.FlushAsync(ct);
        var method = new byte[2];
        await stream.ReadExactlyAsync(method, ct);
        Assert.Equal((byte)0x00, method[1]);

        // BIND（0x02）未实现：应回「命令不支持」0x07 而不是挂住连接。
        await stream.WriteAsync(new byte[] { 0x05, 0x02, 0x00, 0x01, 127, 0, 0, 1, 0x01, 0xBB }, ct);
        await stream.FlushAsync(ct);
        var reply = new byte[10];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(reply, readCts.Token);
        }

        Assert.Equal((byte)0x05, reply[0]);
        Assert.Equal((byte)0x07, reply[1]);
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Socks5_UsernamePasswordAuth_RequiresMatchingCredentials()
    {
        var ct = TestContext.Current.CancellationToken;
        using var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        var echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
        var echoTask = Task.Run(async () =>
        {
            using var accepted = await echoListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(buffer.AsMemory(0, read), ct);
            await stream.FlushAsync(ct);
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                Socks5Username = "alice",
                Socks5Password = "s3cret",
                IdleTimeout = TimeSpan.FromSeconds(5),
            },
            ct);

        // 口令错误：服务端选用户名密码方法，认证回 0x01 后断开。
        using (var rejected = new TcpClient())
        {
            await rejected.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
            var rejectedStream = rejected.GetStream();
            Assert.Equal((byte)0x02, await Socks5NegotiateAsync(rejectedStream, [0x00, 0x02], ct));
            Assert.Equal((byte)0x01, await Socks5AuthenticateAsync(rejectedStream, "alice", "wrong", ct));
        }

        // 口令正确：认证通过后可正常 CONNECT。
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        Assert.Equal((byte)0x02, await Socks5NegotiateAsync(stream, [0x00, 0x02], ct));
        Assert.Equal((byte)0x00, await Socks5AuthenticateAsync(stream, "alice", "s3cret", ct));
        Assert.Equal((byte)0x00, await Socks5RequestConnectAsync(stream, "127.0.0.1", echoPort, ct));

        var payload = Encoding.ASCII.GetBytes("socks-auth");
        await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[payload.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(payload, echoed);
        client.Dispose();
        await proxy.StopAsync(ct);
        await echoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task Socks5_UdpAssociate_RelaysDatagrams()
    {
        var ct = TestContext.Current.CancellationToken;
        using var echoServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var echoPort = ((IPEndPoint)echoServer.Client.LocalEndPoint!).Port;
        var echoTask = Task.Run(async () =>
        {
            var received = await echoServer.ReceiveAsync(ct);
            await echoServer.SendAsync(received.Buffer, received.RemoteEndPoint, ct);
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                IdleTimeout = TimeSpan.FromSeconds(10),
            },
            ct);

        using var control = new TcpClient();
        await control.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var controlStream = control.GetStream();
        Assert.Equal((byte)0x00, await Socks5NegotiateAsync(controlStream, [0x00], ct));

        // UDP ASSOCIATE：目标地址填 0.0.0.0:0，服务端回中继地址。
        await controlStream.WriteAsync(new byte[] { 0x05, 0x03, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
        await controlStream.FlushAsync(ct);
        var associate = new byte[10];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await controlStream.ReadExactlyAsync(associate, readCts.Token);
        }

        Assert.Equal((byte)0x00, associate[1]);
        var relay = new IPEndPoint(new IPAddress(associate.AsSpan(4, 4)), (associate[8] << 8) | associate[9]);

        using var udpClient = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var payload = Encoding.ASCII.GetBytes("udp-hello");
        var datagram = new List<byte> { 0x00, 0x00, 0x00, 0x01, 127, 0, 0, 1, (byte)(echoPort >> 8), (byte)(echoPort & 0xFF) };
        datagram.AddRange(payload);
        await udpClient.SendAsync(datagram.ToArray(), relay, ct);

        UdpReceiveResult reply;
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            reply = await udpClient.ReceiveAsync(readCts.Token);
        }

        Assert.Equal((byte)0x01, reply.Buffer[3]);
        Assert.Equal(payload, reply.Buffer.AsSpan(10).ToArray());
        control.Dispose();
        await proxy.StopAsync(ct);
        await echoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task UpstreamProxy_ForwardsConnectThroughSocks5Upstream()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var head = new byte[2];
            await stream.ReadExactlyAsync(head, ct);
            var methods = new byte[head[1]];
            await stream.ReadExactlyAsync(methods, ct);
            await stream.WriteAsync(new byte[] { 0x05, 0x00 }, ct);

            var request = new byte[4];
            await stream.ReadExactlyAsync(request, ct);
            Assert.Equal((byte)0x01, request[1]);
            Assert.Equal((byte)0x03, request[3]);
            var length = new byte[1];
            await stream.ReadExactlyAsync(length, ct);
            var name = new byte[length[0]];
            await stream.ReadExactlyAsync(name, ct);
            var portBytes = new byte[2];
            await stream.ReadExactlyAsync(portBytes, ct);
            await stream.WriteAsync(new byte[] { 0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
            await stream.FlushAsync(ct);

            var buffer = new byte[1024];
            var read = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(buffer.AsMemory(0, read), ct);
            await stream.FlushAsync(ct);
            return Encoding.ASCII.GetString(name);
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                UpstreamProxy = $"socks5://127.0.0.1:{upstreamPort}",
                IdleTimeout = TimeSpan.FromSeconds(10),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        Assert.Equal((byte)0x00, await Socks5NegotiateAsync(stream, [0x00], ct));
        Assert.Equal((byte)0x00, await Socks5RequestConnectAsync(stream, "example.test", 8080, ct));

        var payload = Encoding.ASCII.GetBytes("up-chain");
        await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[payload.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(payload, echoed);
        Assert.Equal("example.test", await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct));
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task UpstreamProxy_ForwardsConnectThroughHttpUpstream()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var head = new StringBuilder();
            var buffer = new byte[256];
            while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var read = await stream.ReadAsync(buffer, ct);
                Assert.NotEqual(0, read);
                head.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"), ct);
            await stream.FlushAsync(ct);
            var echo = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(buffer.AsMemory(0, echo), ct);
            await stream.FlushAsync(ct);
            return head.ToString();
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Http,
                EnableHttpsInterception = false,
                UpstreamProxy = $"http://user:p%40ss@127.0.0.1:{upstreamPort}",
                IdleTimeout = TimeSpan.FromSeconds(10),
            },
            ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes("CONNECT example.test:8443 HTTP/1.1\r\nHost: example.test:8443\r\n\r\n"), ct);
        await stream.FlushAsync(ct);
        var response = new byte[39];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(response, readCts.Token);
        }

        Assert.StartsWith("HTTP/1.1 200", Encoding.ASCII.GetString(response), StringComparison.Ordinal);

        var payload = Encoding.ASCII.GetBytes("http-up-chain");
        await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
        var echoed = new byte[payload.Length];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.ReadExactlyAsync(echoed, readCts.Token);
        }

        Assert.Equal(payload, echoed);
        var upstreamRequest = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("CONNECT example.test:8443 HTTP/1.1", upstreamRequest, StringComparison.Ordinal);
        Assert.Contains("Proxy-Authorization: Basic dXNlcjpwQHNz", upstreamRequest, StringComparison.Ordinal);
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Socks5_UdpAssociate_ViaUpstreamProxy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstreamRelay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var relayPort = ((IPEndPoint)upstreamRelay.Client.LocalEndPoint!).Port;
        var upstreamEchoTask = Task.Run(async () =>
        {
            var received = await upstreamRelay.ReceiveAsync(ct);
            await upstreamRelay.SendAsync(received.Buffer, received.RemoteEndPoint, ct);
        }, ct);

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var head = new byte[2];
            await stream.ReadExactlyAsync(head, ct);
            var methods = new byte[head[1]];
            await stream.ReadExactlyAsync(methods, ct);
            await stream.WriteAsync(new byte[] { 0x05, 0x00 }, ct);
            var request = new byte[10];
            await stream.ReadExactlyAsync(request, ct);
            Assert.Equal((byte)0x03, request[1]);
            var reply = new List<byte> { 0x05, 0x00, 0x00, 0x01, 127, 0, 0, 1, (byte)(relayPort >> 8), (byte)(relayPort & 0xFF) };
            await stream.WriteAsync(reply.ToArray(), ct);
            await stream.FlushAsync(ct);
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                // 测试结束即释放控制连接。
            }
        }, ct);

        using var proxy = new HttpProxyServer();
        await proxy.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "127.0.0.1",
                Port = 0,
                Protocols = ProxyProtocols.Socks5,
                EnableHttpsInterception = false,
                UpstreamProxy = $"socks5://127.0.0.1:{upstreamPort}",
                IdleTimeout = TimeSpan.FromSeconds(10),
            },
            ct);

        using var control = new TcpClient();
        await control.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var controlStream = control.GetStream();
        Assert.Equal((byte)0x00, await Socks5NegotiateAsync(controlStream, [0x00], ct));
        await controlStream.WriteAsync(new byte[] { 0x05, 0x03, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
        await controlStream.FlushAsync(ct);
        var associate = new byte[10];
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await controlStream.ReadExactlyAsync(associate, readCts.Token);
        }

        Assert.Equal((byte)0x00, associate[1]);
        var relay = new IPEndPoint(new IPAddress(associate.AsSpan(4, 4)), (associate[8] << 8) | associate[9]);

        // 目标填不可达地址：数据报必须经上游中继，原样回显才能拿到。
        var payload = Encoding.ASCII.GetBytes("udp-upstream");
        var datagram = new List<byte> { 0x00, 0x00, 0x00, 0x01, 1, 2, 3, 4, 0x27, 0x0F };
        datagram.AddRange(payload);
        using var udpClient = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await udpClient.SendAsync(datagram.ToArray(), relay, ct);

        UdpReceiveResult reply;
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            reply = await udpClient.ReceiveAsync(readCts.Token);
        }

        Assert.Equal(datagram.ToArray(), reply.Buffer);
        control.Dispose();
        await proxy.StopAsync(ct);
        await upstreamEchoTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task HttpForward_PairingHost_ServesRootCertificate()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-pairing-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens Pairing CA"));
        using var proxy = new HttpProxyServer(certificates: ca);
        await proxy.StartAsync(new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0, EnableHttpsInterception = false }, ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes("GET http://netlens.lan/ca.pem HTTP/1.1\r\nHost: netlens.lan\r\n\r\n"), ct);
        await stream.FlushAsync(ct);

        using var buffer = new MemoryStream();
        using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            await stream.CopyToAsync(buffer, readCts.Token);
        }

        var response = Encoding.UTF8.GetString(buffer.ToArray());
        Assert.StartsWith("HTTP/1.1 200 OK", response, StringComparison.Ordinal);
        Assert.Contains("BEGIN CERTIFICATE", response, StringComparison.Ordinal);
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    /// <summary>完成 SOCKS5 无认证协商与 CONNECT（域名类型地址），返回应答码。</summary>
    private static async Task<byte> Socks5ConnectAsync(Stream stream, string host, int port, CancellationToken ct)
    {
        Assert.Equal((byte)0x00, await Socks5NegotiateAsync(stream, [0x00], ct));
        return await Socks5RequestConnectAsync(stream, host, port, ct);
    }

    /// <summary>发起 SOCKS5 方法协商，返回服务端选择的方法。</summary>
    private static async Task<byte> Socks5NegotiateAsync(Stream stream, byte[] methods, CancellationToken ct)
    {
        var request = new List<byte> { 0x05, (byte)methods.Length };
        request.AddRange(methods);
        await stream.WriteAsync(request.ToArray(), ct);
        await stream.FlushAsync(ct);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, ct);
        Assert.Equal((byte)0x05, reply[0]);
        return reply[1];
    }

    /// <summary>发送 RFC 1929 用户名密码认证，返回认证结果码。</summary>
    private static async Task<byte> Socks5AuthenticateAsync(Stream stream, string user, string password, CancellationToken ct)
    {
        var userBytes = Encoding.UTF8.GetBytes(user);
        var passBytes = Encoding.UTF8.GetBytes(password);
        var request = new List<byte> { 0x01, (byte)userBytes.Length };
        request.AddRange(userBytes);
        request.Add((byte)passBytes.Length);
        request.AddRange(passBytes);
        await stream.WriteAsync(request.ToArray(), ct);
        await stream.FlushAsync(ct);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, ct);
        Assert.Equal((byte)0x01, reply[0]);
        return reply[1];
    }

    /// <summary>发送 SOCKS5 CONNECT（域名类型地址），返回应答码。</summary>
    private static async Task<byte> Socks5RequestConnectAsync(Stream stream, string host, int port, CancellationToken ct)
    {
        var name = Encoding.ASCII.GetBytes(host);
        var request = new List<byte> { 0x05, 0x01, 0x00, 0x03, (byte)name.Length };
        request.AddRange(name);
        request.Add((byte)(port >> 8));
        request.Add((byte)(port & 0xFF));
        await stream.WriteAsync(request.ToArray(), ct);
        await stream.FlushAsync(ct);
        var reply = new byte[10];
        await stream.ReadExactlyAsync(reply, ct);
        Assert.Equal((byte)0x05, reply[0]);
        return reply[1];
    }

    private static async Task<string> SendThroughProxyAsync(int proxyPort, string request, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), ct);
        await stream.FlushAsync(ct);
        return Encoding.ASCII.GetString(await ReadToEndAsync(stream, ct));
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
}

/// <summary><see cref="PacketSender"/> 本机回环收发与预期失败返回。</summary>
public sealed class PacketSenderTests
{
    [Fact]
    public async Task Udp_SendsDatagramRepeatedly()
    {
        var ct = TestContext.Current.CancellationToken;
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
        var sender = new PacketSender();
        var payload = Encoding.ASCII.GetBytes("udp-sender-payload");
        var planId = Guid.NewGuid();
        var plan = new SendPlan(
            "udp-test",
            SendTransport.Udp,
            new Endpoint(IPAddress.Loopback, 0),
            new Endpoint(IPAddress.Loopback, port),
            payload,
            RepeatCount: 2,
            Interval: TimeSpan.FromMilliseconds(1),
            Id: planId);

        var result = await sender.SendAsync(plan, ct);

        Assert.True(result.IsSuccess);
        var receipt = result.Value!;
        Assert.Equal(planId, receipt.PlanId);
        Assert.Equal(SendTransport.Udp, receipt.Transport);
        Assert.Equal(2, receipt.SentCount);
        Assert.Equal(0, receipt.FailedCount);
        Assert.Equal(payload.Length * 2, receipt.BytesSent);
        Assert.Null(receipt.Error);

        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        receiveCts.CancelAfter(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 2; i++)
        {
            var received = await receiver.ReceiveAsync(receiveCts.Token);
            Assert.Equal(payload, received.Buffer);
        }
    }

    [Fact]
    public async Task Tcp_ConnectsWritesPayloadAndClosesSendSide()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var receiveTask = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            using var buffer = new MemoryStream();
            var chunk = new byte[1024];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct);
                if (read == 0)
                {
                    break;
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }, ct);
        var payload = Encoding.ASCII.GetBytes("tcp-sender-payload");
        var plan = new SendPlan(
            "tcp-test",
            SendTransport.Tcp,
            new Endpoint(IPAddress.Any, 0),
            new Endpoint(IPAddress.Loopback, port),
            payload);
        var sender = new PacketSender();

        var result = await sender.SendAsync(plan, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.SentCount);
        Assert.Equal(payload.Length, result.Value.BytesSent);
        var received = await receiveTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(payload, received);
    }

    [Fact]
    public async Task RawAndInvalidPlans_ReturnStructuredFailures()
    {
        var ct = TestContext.Current.CancellationToken;
        var sender = new PacketSender();
        var payload = Encoding.ASCII.GetBytes("x");

        var raw = await sender.SendAsync(
            new SendPlan("raw", SendTransport.Raw, new Endpoint(IPAddress.Loopback, 0), new Endpoint(IPAddress.Loopback, 9), payload),
            ct);
        Assert.False(raw.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, raw.Error!.Kind);
        Assert.Equal("sender.raw_unsupported", raw.Error.Code);

        var badRepeat = await sender.SendAsync(
            new SendPlan("repeat", SendTransport.Udp, new Endpoint(IPAddress.Loopback, 0), new Endpoint(IPAddress.Loopback, 9), payload, RepeatCount: 0),
            ct);
        Assert.False(badRepeat.IsSuccess);
        Assert.Equal(ErrorKind.Validation, badRepeat.Error!.Kind);
        Assert.Equal("sender.invalid_repeat_count", badRepeat.Error.Code);

        var badTarget = await sender.SendAsync(
            new SendPlan("target", SendTransport.Udp, new Endpoint(IPAddress.Loopback, 0), new Endpoint(IPAddress.Loopback, 0), payload),
            ct);
        Assert.False(badTarget.IsSuccess);
        Assert.Equal("sender.invalid_target", badTarget.Error!.Code);
    }
}

/// <summary><see cref="ProxyService"/> 编排：启停与状态、CA 就绪/安装、系统代理启用与恢复。</summary>
public sealed class ProxyServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ProxyServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public async Task StartAndStop_DelegatesToServerAndReportsStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new HttpProxyServer();
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca")));
        var systemProxy = new RecordingSystemProxy();
        using var service = new ProxyService(server, new TrustControlledCa(ca), systemProxy);

        var started = await service.StartAsync(new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0, EnableHttpsInterception = false }, ct);
        Assert.True(started.Running);
        Assert.InRange(started.Port, 1, 65535);
        Assert.Null(started.Warning);
        var current = await service.GetStatusAsync();
        Assert.Equal(started.Port, current.Port);
        Assert.Equal(ProxyState.Running, current.State);

        await service.StopAsync(ct);
        var stopped = await service.GetStatusAsync();
        Assert.False(stopped.Running);
        Assert.Equal(ProxyState.Stopped, stopped.State);
        Assert.Equal(0, systemProxy.RestoreCalls);
    }

    [Fact]
    public async Task EnsureCertificate_InstallsWhenUntrustedAndReportsFailureHint()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new HttpProxyServer();
        using var rawCa = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca"), CommonName: "NetLens Test CA"));
        var fakeCa = new TrustControlledCa(rawCa);
        using var service = new ProxyService(server, fakeCa, new RecordingSystemProxy());

        fakeCa.InstallSucceeds = true;
        var installed = await service.EnsureCertificateAsync(machineScope: false, ct);
        Assert.True(installed.RootExists);
        Assert.True(installed.Trusted);
        Assert.Null(installed.Warning);
        Assert.Equal(1, fakeCa.InstallCalls);
        Assert.False(fakeCa.LastMachineScope);
        Assert.Contains("NetLens Test CA", installed.Subject ?? string.Empty, StringComparison.Ordinal);
        Assert.NotNull(installed.Thumbprint);
        Assert.True(installed.NotAfter > installed.NotBefore);

        var alreadyTrusted = await service.EnsureCertificateAsync(machineScope: true, ct);
        Assert.True(alreadyTrusted.Trusted);
        Assert.Equal(1, fakeCa.InstallCalls);

        fakeCa.Trusted = false;
        fakeCa.InstallSucceeds = false;
        var denied = await service.EnsureCertificateAsync(machineScope: true, ct);
        Assert.False(denied.Trusted);
        Assert.Equal(2, fakeCa.InstallCalls);
        Assert.True(fakeCa.LastMachineScope);
        Assert.Contains("需要管理员权限", denied.Warning ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnsureCertificateUseCase_InstallFlagControlsInstallAndReportsUnsupported()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new HttpProxyServer();
        using var rawCa = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca"), CommonName: "NetLens UseCase CA"));
        var fakeCa = new TrustControlledCa(rawCa) { InstallSucceeds = true };
        using var service = new ProxyService(server, fakeCa, new RecordingSystemProxy());
        var useCase = new EnsureCertificateUseCase(service, new UseCaseRunner(NullLogSink.Instance, SystemClock.Instance));

        var readOnly = await useCase.ExecuteAsync(install: false, machineScope: false, exportPath: null, ct);
        Assert.True(readOnly.IsSuccess, readOnly.Error?.Message);
        Assert.False(readOnly.Value!.Trusted);
        Assert.Equal(0, fakeCa.InstallCalls);

        var installed = await useCase.ExecuteAsync(install: true, machineScope: false, exportPath: null, ct);
        Assert.True(installed.Value!.Trusted);
        Assert.Null(installed.Value!.Warning);
        Assert.Equal(1, fakeCa.InstallCalls);
        Assert.Contains("NetLens UseCase CA", installed.Value!.Subject ?? string.Empty, StringComparison.Ordinal);

        var exportTarget = Path.Combine(_workspace, "exported-ca.pem");
        var exported = await useCase.ExecuteAsync(install: false, machineScope: false, exportPath: exportTarget, ct);
        Assert.True(exported.IsSuccess, exported.Error?.Message);
        Assert.Equal(Path.GetFullPath(exportTarget), exported.Value!.ExportPath);
        var pem = await File.ReadAllTextAsync(exportTarget, ct);
        Assert.Contains("BEGIN CERTIFICATE", pem, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", pem, StringComparison.Ordinal);

        var unsupported = await new EnsureCertificateUseCase(null, new UseCaseRunner(NullLogSink.Instance, SystemClock.Instance))
            .ExecuteAsync(install: true, machineScope: false, exportPath: null, ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal("app.proxy.certificate_unsupported", unsupported.Error!.Code);
    }

    [Fact]
    public async Task SystemProxy_RequiresRunningProxyThenEnablesAndRestores()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new HttpProxyServer();
        using var rawCa = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca")));
        var systemProxy = new RecordingSystemProxy();
        using var service = new ProxyService(server, new TrustControlledCa(rawCa), systemProxy);

        var notRunning = await Assert.ThrowsAsync<NetLensException>(() => service.EnableSystemProxyAsync(ct));
        Assert.Equal(ErrorKind.Validation, notRunning.Error.Kind);
        Assert.Equal("proxy.not_running", notRunning.Code);

        var status = await service.StartAsync(
            new ProxyOptions
            {
                ListenAddress = "0.0.0.0",
                Port = 0,
                BypassHosts = ["*.local", "localhost"],
                EnableLoopbackBypass = true,
            },
            ct);
        await service.EnableSystemProxyAsync(ct);
        var settings = systemProxy.LastEnabled!;
        Assert.NotNull(settings);
        Assert.Equal("127.0.0.1", settings.Host);
        Assert.Equal(status.Port, settings.Port);
        Assert.Equal("*.local;localhost", settings.BypassList);
        Assert.True(settings.BypassLocal);
        Assert.Equal(1, systemProxy.EnableCalls);

        await service.EnableSystemProxyAsync(ct);
        Assert.Equal(1, systemProxy.EnableCalls);

        await service.RestoreSystemProxyAsync(ct);
        Assert.Equal(1, systemProxy.RestoreCalls);
        Assert.Equal(systemProxy.SnapshotToReturn, systemProxy.LastRestored);
        await service.RestoreSystemProxyAsync(ct);
        Assert.Equal(1, systemProxy.RestoreCalls);

        await service.EnableSystemProxyAsync(ct);
        await service.StopAsync(ct);
        Assert.Equal(2, systemProxy.RestoreCalls);
    }

    [Fact]
    public async Task UnsupportedSystemProxy_PropagatesStructuredError()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new HttpProxyServer();
        using var rawCa = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(_workspace, "ca")));
        using (var service = new ProxyService(server, new TrustControlledCa(rawCa), new UnsupportedSystemProxy()))
        {
            await service.StartAsync(new ProxyOptions { ListenAddress = "127.0.0.1", Port = 0 }, ct);
            var ex = await Assert.ThrowsAsync<NetLensException>(() => service.EnableSystemProxyAsync(ct));
            Assert.Equal(ErrorKind.Unsupported, ex.Error.Kind);
            Assert.Equal("proxy.system_proxy_unsupported", ex.Code);
            await service.StopAsync(ct);
        }

        Assert.Equal(ProxyState.Stopped, server.State);
    }

    private sealed class TrustControlledCa : ICertificateAuthority
    {
        private readonly CertificateAuthority _inner;

        public TrustControlledCa(CertificateAuthority inner) => _inner = inner;

        public bool Trusted { get; set; }

        public bool InstallSucceeds { get; set; }

        public int InstallCalls { get; private set; }

        public bool? LastMachineScope { get; private set; }

        public Task<X509Certificate2> EnsureRootAsync(CancellationToken ct) => _inner.EnsureRootAsync(ct);

        public X509Certificate2 IssueHostCertificate(string host, DateTimeOffset notBefore, DateTimeOffset notAfter) =>
            _inner.IssueHostCertificate(host, notBefore, notAfter);

        public Task<CertificateInstallResult> InstallRootAsync(bool machineScope, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            InstallCalls++;
            LastMachineScope = machineScope;
            if (InstallSucceeds)
            {
                Trusted = true;
                return Task.FromResult(new CertificateInstallResult(true, machineScope, "test-thumbprint", "根证书已安装。"));
            }

            return Task.FromResult(new CertificateInstallResult(false, machineScope, "test-thumbprint", "安装根证书被拒绝：需要管理员权限。"));
        }

        public bool IsRootTrusted() => Trusted;

        public string ExportRootPem() => _inner.ExportRootPem();
    }

    private sealed class RecordingSystemProxy : ISystemProxy
    {
        public SystemProxySettings? LastEnabled { get; private set; }

        public SystemProxySnapshot? LastRestored { get; private set; }

        public SystemProxySnapshot SnapshotToReturn { get; set; } = new(null, false, DateTimeOffset.UtcNow);

        public int EnableCalls { get; private set; }

        public int RestoreCalls { get; private set; }

        public Task<SystemProxyState> GetStateAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new SystemProxyState(LastEnabled is not null, LastEnabled?.Host, LastEnabled?.Port, LastEnabled?.BypassList));
        }

        public Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            EnableCalls++;
            LastEnabled = settings;
            return Task.FromResult(SnapshotToReturn);
        }

        public Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            RestoreCalls++;
            LastRestored = snapshot;
            LastEnabled = null;
            return Task.CompletedTask;
        }
    }
}

/// <summary><see cref="RuleService"/> 编排：校验保存/排序/启停/删除/脚本宿主清单与断点等待放行。</summary>
public sealed class RuleServiceTests
{
    private static RuleDefinition CreateRule(string name, int priority = 0) =>
        new()
        {
            Name = name,
            Enabled = true,
            Priority = priority,
            Scope = RuleScope.AppPlane,
            Phase = RulePhase.Request,
            Condition = new RuleCondition { HostPattern = "*.example.com", Method = "GET" },
            Actions = [new ActionDescriptor("Block")],
            Tags = ["test"],
        };

    [Fact]
    public async Task ValidateAndSave_RejectsInvalidRuleAndAssignsIdForValidRule()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var service = new RuleService(store, new BreakpointManager());

        var invalid = await service.ValidateAndSaveAsync(
            new RuleDefinition { Name = " ", Phase = RulePhase.Packet, Actions = [] },
            ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("rule.invalid", invalid.Error.Code);
        Assert.Empty(store.Snapshot());

        var valid = await service.ValidateAndSaveAsync(CreateRule("block example", 10), ct);
        Assert.True(valid.IsSuccess);
        var saved = Assert.Single(service.List());
        Assert.NotEqual(Guid.Empty, saved.Id);
        Assert.Equal("block example", saved.Name);
        Assert.True(saved.Enabled);

        var badRegex = await service.ValidateAndSaveAsync(
            CreateRule("bad regex") with { Condition = new RuleCondition { PathRegex = "[" } },
            ct);
        Assert.False(badRegex.IsSuccess);
        Assert.Contains("PathRegex", badRegex.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_SetEnabled_Delete_AreOrderedAndReportMissingRules()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var service = new RuleService(store, new BreakpointManager());

        var low = CreateRule("alpha", 1);
        var high = CreateRule("beta", 20);
        var highId = Guid.NewGuid();
        var savedHigh = await service.ValidateAndSaveAsync(high with { Id = highId }, ct);
        var savedLow = await service.ValidateAndSaveAsync(low, ct);
        Assert.True(savedHigh.IsSuccess);
        Assert.True(savedLow.IsSuccess);

        var list = service.List();
        Assert.Equal(2, list.Count);
        Assert.Equal(highId, list[0].Id);
        Assert.Equal(20, list[0].Priority);

        var disabled = await service.SetEnabledAsync(highId, false, ct);
        Assert.True(disabled.IsSuccess);
        Assert.False(service.List().Single(rule => rule.Id == highId).Enabled);

        var missing = await service.SetEnabledAsync(Guid.NewGuid(), true, ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("rule.not_found", missing.Error.Code);

        var emptyId = await service.SetEnabledAsync(Guid.Empty, true, ct);
        Assert.Equal(ErrorKind.Validation, emptyId.Error!.Kind);
        Assert.Equal("rule.invalid_id", emptyId.Error.Code);

        var deleted = await service.DeleteAsync(highId, ct);
        Assert.True(deleted.IsSuccess);
        Assert.Single(service.List());
        var deleteAgain = await service.DeleteAsync(highId, ct);
        Assert.False(deleteAgain.IsSuccess);
        Assert.Equal("rule.not_found", deleteAgain.Error!.Code);
        Assert.True((await service.ReloadAsync(ct)).IsSuccess);
    }

    [Fact]
    public void ScriptHosts_AreUnavailableWithReasons()
    {
        var service = new RuleService(new InMemoryRuleStore(), new BreakpointManager());
        var hosts = service.ScriptHosts();
        Assert.Equal(3, hosts.Count);
        Assert.All(hosts, host =>
        {
            Assert.False(host.Available);
            Assert.False(string.IsNullOrWhiteSpace(host.UnavailableReason));
            Assert.NotEmpty(host.Id);
        });
    }

    [Fact]
    public async Task Breakpoint_WaitResumeAbortTimeout_AndMissingPause()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new RuleService(new InMemoryRuleStore(), new BreakpointManager());

        var wait = service.WaitAtBreakpointAsync(new BreakpointRequest("Request", "GET /a"), ct);
        await WaitUntilAsync(() => service.ActiveBreakpoints.Count == 1, ct);
        var session = service.ActiveBreakpoints[0];
        Assert.Equal("Request", session.Phase);
        var edit = new BreakpointEdit(Method: "POST", Url: "http://example.com/b");
        await service.ResumeAsync(session.PauseId, edit, ct);
        var resumed = await wait.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(session.PauseId, resumed.PauseId);
        Assert.Equal(BreakpointVerdict.Resume, resumed.Verdict);
        Assert.Equal("POST", resumed.Edit!.Method);
        Assert.False(resumed.TimedOut);
        Assert.Empty(service.ActiveBreakpoints);

        var abortWait = service.WaitAtBreakpointAsync(new BreakpointRequest("Response", "slow response"), ct);
        await WaitUntilAsync(() => service.ActiveBreakpoints.Count == 1, ct);
        await service.AbortAsync(service.ActiveBreakpoints[0].PauseId, ct);
        var aborted = await abortWait.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(BreakpointVerdict.Abort, aborted.Verdict);
        Assert.Null(aborted.Edit);

        var timeout = await service.WaitAtBreakpointAsync(
            new BreakpointRequest("Packet", "auto resume", AutoResumeAfter: TimeSpan.FromMilliseconds(50)),
            ct);
        Assert.Equal(BreakpointVerdict.Timeout, timeout.Verdict);
        Assert.True(timeout.TimedOut);
        Assert.Null(timeout.Edit);

        var missingResume = await Assert.ThrowsAsync<NetLensException>(() => service.ResumeAsync(Guid.NewGuid(), null, ct));
        Assert.Equal(ErrorKind.NotFound, missingResume.Error.Kind);
        Assert.Equal("app.rule.breakpoint_not_found", missingResume.Code);
        var missingAbort = await Assert.ThrowsAsync<NetLensException>(() => service.AbortAsync(Guid.NewGuid(), ct));
        Assert.Equal("app.rule.breakpoint_not_found", missingAbort.Code);

        var invalidRequest = await Assert.ThrowsAsync<NetLensException>(() =>
            service.WaitAtBreakpointAsync(new BreakpointRequest(" ", "summary"), ct));
        Assert.Equal("rule.breakpoint_invalid", invalidRequest.Code);
    }

    [Fact]
    public async Task Breakpoint_ExceedingMaxPaused_ThrowsLimitError()
    {
        var ct = TestContext.Current.CancellationToken;
        var manager = new BreakpointManager(new BreakpointSettings { AutoResume = TimeSpan.FromMinutes(1), MaxPaused = 1 });
        var service = new RuleService(new InMemoryRuleStore(), manager);
        var first = service.WaitAtBreakpointAsync(new BreakpointRequest("Request", "first"), ct);
        await WaitUntilAsync(() => service.ActiveBreakpoints.Count == 1, ct);

        var limit = await Assert.ThrowsAsync<NetLensException>(() =>
            service.WaitAtBreakpointAsync(new BreakpointRequest("Request", "second"), ct));
        Assert.Equal(ErrorKind.Validation, limit.Error.Kind);
        Assert.Equal("rule.breakpoint_limit", limit.Code);

        await service.AbortAsync(service.ActiveBreakpoints[0].PauseId, ct);
        var decision = await first.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(BreakpointVerdict.Abort, decision.Verdict);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("等待条件超时。");
            }

            await Task.Delay(10, ct);
        }
    }
}

/// <summary><see cref="ReplayService"/>：包载荷重放、事务重放、截断/跳过统计与发送计划回执。</summary>
public sealed class ReplayServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ReplayServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public async Task ReplayPackets_ExtractsTcpUdpPayloadsAndReportsProgress()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var udpReceiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var udpPort = ((IPEndPoint)udpReceiver.Client.LocalEndPoint!).Port;
        using var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        var tcpPort = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
        var tcpReceiveTask = Task.Run(async () =>
        {
            using var accepted = await tcpListener.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            using var buffer = new MemoryStream();
            var chunk = new byte[1024];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct);
                if (read == 0)
                {
                    break;
                }

                buffer.Write(chunk, 0, read);
            }

            return Encoding.ASCII.GetString(buffer.ToArray());
        }, ct);

        var udpPayload = Encoding.ASCII.GetBytes("udp-replay-payload");
        var tcpPayload = Encoding.ASCII.GetBytes("tcp-replay-payload");
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "replay.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.UdpFrame([127, 0, 0, 2], [127, 0, 0, 1], 41000, (ushort)udpPort, udpPayload)),
            (start.AddMilliseconds(5), PcapFixture.TcpFrame([127, 0, 0, 2], [127, 0, 0, 1], 42000, (ushort)tcpPort, 1000u, 0u, 0x18, tcpPayload)),
        ]));
        var imported = await host.ImportUseCase().ExecuteAsync(path, "replay", ct);
        Assert.True(imported.IsSuccess);
        var sessionId = imported.Value!.SessionId;
        long? udpId = null;
        long? tcpId = null;
        await foreach (var packet in host.Query.EnumerateSessionAsync(sessionId, ct))
        {
            if (packet.FlowKey?.Transport == ProtocolId.Udp)
            {
                udpId = packet.Id;
            }
            else if (packet.FlowKey?.Transport == ProtocolId.Tcp)
            {
                tcpId = packet.Id;
            }
        }

        Assert.NotNull(udpId);
        Assert.NotNull(tcpId);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);
        var progressEvents = new List<ReplayProgress>();
        var progress = new SynchronousProgress<ReplayProgress>(progressEvents.Add);

        var summary = await service.ReplayPacketsAsync([udpId!.Value, tcpId!.Value], new ReplayOptions(), progress, ct);

        Assert.Equal(2, summary.Requested);
        Assert.Equal(2, summary.Attempted);
        Assert.Equal(2, summary.Succeeded);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(0, summary.Skipped);
        Assert.Equal(udpPayload.Length + tcpPayload.Length, summary.BytesSent);
        Assert.False(summary.Truncated);
        Assert.Empty(summary.FailedIds);
        Assert.Null(summary.Warning);
        Assert.Equal(2, progressEvents.Count);
        Assert.All(progressEvents, item => Assert.True(item.Succeeded));
        var completedCounts = progressEvents.Select(static item => item.Completed).ToArray();
        Assert.Equal(1, completedCounts[0]);
        Assert.Equal(2, completedCounts[1]);
        Assert.All(progressEvents, item => Assert.Equal(2, item.Total));

        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        receiveCts.CancelAfter(TimeSpan.FromSeconds(10));
        var datagram = await udpReceiver.ReceiveAsync(receiveCts.Token);
        Assert.Equal(udpPayload, datagram.Buffer);
        var tcpText = await tcpReceiveTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal("tcp-replay-payload", tcpText);
    }

    [Fact]
    public async Task ReplayPackets_SkipsMissingTruncatesAndValidatesOptions()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var udpReceiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var udpPort = ((IPEndPoint)udpReceiver.Client.LocalEndPoint!).Port;
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "skip.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.UdpFrame([127, 0, 0, 2], [127, 0, 0, 1], 41000, (ushort)udpPort, Encoding.ASCII.GetBytes("skip-check"))),
        ]));
        var imported = await host.ImportUseCase().ExecuteAsync(path, "skip", ct);
        Assert.True(imported.IsSuccess);
        long packetId = 0;
        await foreach (var packet in host.Query.EnumerateSessionAsync(imported.Value!.SessionId, ct))
        {
            packetId = packet.Id;
        }

        Assert.True(packetId > 0);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);
        var events = new List<ReplayProgress>();
        var summary = await service.ReplayPacketsAsync(
            [999_999L, packetId, packetId],
            new ReplayOptions(MaxPackets: 1),
            new SynchronousProgress<ReplayProgress>(events.Add),
            ct);

        Assert.Equal(3, summary.Requested);
        Assert.Equal(0, summary.Attempted);
        Assert.Equal(0, summary.Succeeded);
        Assert.Equal(3, summary.Skipped);
        Assert.True(summary.Truncated);
        Assert.Equal(3, summary.FailedIds.Count);
        Assert.Equal(999_999L, summary.FailedIds[0]);
        Assert.Equal(packetId, summary.FailedIds[1]);
        Assert.Equal(packetId, summary.FailedIds[2]);
        Assert.Contains("MaxPackets=1", summary.Warning ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("缺少必要数据", summary.Warning ?? string.Empty, StringComparison.Ordinal);
        var single = Assert.Single(events);
        Assert.False(single.Succeeded);
        Assert.Equal(1, single.Completed);
        Assert.Equal(1, single.Total);
        Assert.Contains("包不存在", single.Error ?? string.Empty, StringComparison.Ordinal);

        var badRepeat = await Assert.ThrowsAsync<NetLensException>(() =>
            service.ReplayPacketsAsync([packetId], new ReplayOptions(RepeatCount: 0), null, ct));
        Assert.Equal(ErrorKind.Validation, badRepeat.Error.Kind);
        Assert.Equal("replay.invalid_repeat_count", badRepeat.Code);

        var badInterval = await Assert.ThrowsAsync<NetLensException>(() =>
            service.ReplayPacketsAsync([packetId], new ReplayOptions(Interval: TimeSpan.FromMilliseconds(-1)), null, ct));
        Assert.Equal("replay.invalid_interval", badInterval.Code);

        var badSession = await Assert.ThrowsAsync<NetLensException>(() =>
            service.ReplayExchangesAsync(0, [1], new ReplayOptions(), null, ct));
        Assert.Equal("replay.invalid_session", badSession.Code);

        var empty = await service.ReplayPacketsAsync([], new ReplayOptions(), null, ct);
        Assert.Equal(0, empty.Requested);
        Assert.Empty(empty.FailedIds);
    }

    [Fact]
    public async Task SendAsync_ReturnsFailureReceiptWithoutThrowing()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);
        var planId = Guid.NewGuid();
        var receipt = await service.SendAsync(
            new SendPlan("raw", SendTransport.Raw, new Endpoint(IPAddress.Loopback, 0), new Endpoint(IPAddress.Loopback, 9), [1], Id: planId),
            ct);

        Assert.False(receipt.IsSuccess);
        Assert.Equal(planId, receipt.PlanId);
        Assert.Equal(SendTransport.Raw, receipt.Transport);
        Assert.Equal(0, receipt.SentCount);
        Assert.Equal(1, receipt.FailedCount);
        Assert.True(receipt.StoppedOnError);
        Assert.Equal("sender.raw_unsupported", receipt.Error!.Code);
    }

    [Fact]
    public async Task ReplayExchanges_RebuildsHttpRequestAndLocatesAcrossSessions()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var response1 = "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK";
        var request1 = $"GET /hello?x=1 HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nUser-Agent: netlens-test\r\n\r\n";
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        byte[] clientIp = [127, 0, 0, 2];
        byte[] serverIp = [127, 0, 0, 1];
        var requestBytes = Encoding.ASCII.GetBytes(request1);
        var responseBytes = Encoding.ASCII.GetBytes(response1);
        var path = Path.Combine(_workspace, "exchange.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.TcpFrame(clientIp, serverIp, 12345, (ushort)port, 1000u, 0u, 0x18, requestBytes)),
            (start.AddMilliseconds(10), PcapFixture.TcpFrame(serverIp, clientIp, (ushort)port, 12345, 5000u, 1000u + (uint)requestBytes.Length, 0x18, responseBytes)),
        ]));
        var imported = await host.ImportUseCase().ExecuteAsync(path, "exchange-replay", ct);
        Assert.True(imported.IsSuccess);
        var sessionId = imported.Value!.SessionId;
        var exchanges = new List<Exchange>();
        await foreach (var exchange in host.Query.QueryExchangesAsync(new ExchangeQuery(sessionId), ct))
        {
            exchanges.Add(exchange);
        }

        var only = Assert.Single(exchanges);
        Assert.Equal($"127.0.0.1:{port}", only.Request.Host);
        var service = new ReplayService(new PacketSender(), host.Store, host.Inspection, host.Query);

        var sessionAccept = AcceptAndReadAsync(listener, ct);
        var summary = await service.ReplayExchangesAsync(sessionId, [only.Id], new ReplayOptions(), null, ct);
        Assert.Equal(1, summary.Requested);
        Assert.Equal(1, summary.Attempted);
        Assert.Equal(1, summary.Succeeded);
        Assert.Equal(0, summary.Skipped);
        Assert.True(summary.BytesSent > 0);
        Assert.Null(summary.Warning);
        var received = await sessionAccept.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("GET /hello?x=1 HTTP/1.1\r\n", received, StringComparison.Ordinal);
        Assert.Contains($"Host: 127.0.0.1:{port}\r\n", received, StringComparison.Ordinal);
        Assert.Contains("User-Agent: netlens-test\r\n", received, StringComparison.Ordinal);
        Assert.Contains("Connection: close\r\n", received, StringComparison.Ordinal);

        var acrossAccept = AcceptAndReadAsync(listener, ct);
        var across = await service.ReplayExchangesAsync([only.Id], new ReplayOptions(), ct);
        Assert.Equal(1, across.Succeeded);
        Assert.Contains("未指定会话", across.Warning ?? string.Empty, StringComparison.Ordinal);
        var acrossReceived = await acrossAccept.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("GET /hello?x=1 HTTP/1.1\r\n", acrossReceived, StringComparison.Ordinal);

        var missing = await service.ReplayExchangesAsync(sessionId, [999L], new ReplayOptions(), null, ct);
        Assert.Equal(0, missing.Attempted);
        Assert.Equal(1, missing.Skipped);
        var missingIds = Assert.Single(missing.FailedIds);
        Assert.Equal(999L, missingIds);
        Assert.NotNull(missing.Warning);
    }

    private static async Task<string> AcceptAndReadAsync(TcpListener listener, CancellationToken ct)
    {
        using var accepted = await listener.AcceptTcpClientAsync(ct);
        var stream = accepted.GetStream();
        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.Latin1.GetString(buffer.ToArray());
    }

    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }
}
