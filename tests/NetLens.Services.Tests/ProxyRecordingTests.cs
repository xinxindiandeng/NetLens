namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Proxy;
using NetLens.Services.Proxy;
using Xunit;

/// <summary>
/// 代理明文落库（<see cref="ProxySessionRecorder"/>）端到端测试：HTTP 转发与 HTTPS 解密（MITM）的明文经合成 TCP 帧
/// 走统一管线落入代理会话后，既有 HTTP 会话拼装/查询可直接看到 <see cref="ExchangeOrigin.Proxy"/> 事务；
/// 并覆盖回调异常隔离、未登记连接、重复关闭与重复收尾等边界。
/// </summary>
public sealed class ProxyRecordingTests
{
    [Fact]
    public async Task HttpForward_RecordsPlaintextAsProxyExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        using var proxy = new HttpProxyServer(plaintext: recorder);
        var sessionId = await recorder.OpenSessionAsync("proxy-http", ct);
        await proxy.StartAsync(NewOptions(), ct);

        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstream.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            var request = await ReadHeaderAsync(stream, ct);
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello"),
                ct);
            await stream.FlushAsync(ct);
            return request;
        }, ct);

        var response = await SendThroughProxyAsync(
            proxy.Snapshot().Port,
            $"GET http://127.0.0.1:{upstreamPort}/hello?x=1 HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\nConnection: close\r\n\r\n",
            ct);
        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        var seen = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("/hello?x=1", seen, StringComparison.Ordinal);

        await proxy.StopAsync(ct);
        var summary = await recorder.CompleteAsync(ct);

        Assert.Equal(sessionId, summary.SessionId);
        Assert.Equal(1, summary.Connections);
        Assert.Equal(0, summary.DecryptedConnections);
        Assert.Equal(1, summary.Exchanges);
        Assert.True(summary.Packets > 0);

        var exchange = Assert.Single(await QueryExchangesAsync(host, sessionId, ct));
        Assert.Equal(ExchangeOrigin.Proxy, exchange.Origin);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/hello", exchange.Request.Path);
        Assert.Equal("x=1", exchange.Request.QueryString);
        Assert.NotNull(exchange.Response);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("hello", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));

        var session = await host.Store.GetSessionAsync(sessionId, ct);
        Assert.NotNull(session);
        Assert.Equal(CaptureMode.Proxy, session!.Mode);
        Assert.Equal(CaptureSourceKind.Proxy, session.SourceKind);
        Assert.Equal(SessionState.Closed, session.State);
        Assert.Equal(summary.Packets, session.PacketCount);
        Assert.Equal(summary.Bytes, session.ByteCount);
    }

    [Fact]
    public async Task Mitm_RecordsDecryptedExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-record-mitm-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens Proxy Record Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = upstreamCert }, ct);
            var request = await ReadHeaderAsync(tls, ct);
            await tls.WriteAsync(
                Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello"),
                ct);
            await tls.FlushAsync(ct);
            return request;
        }, ct);

        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        using var proxy = new HttpProxyServer(certificates: ca, plaintext: recorder);
        var sessionId = await recorder.OpenSessionAsync("proxy-mitm", ct);
        await proxy.StartAsync(NewOptions(enableHttpsInterception: true), ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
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
        var seen = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Contains("GET /secure HTTP/1.1", seen, StringComparison.Ordinal);

        client.Dispose();
        await proxy.StopAsync(ct);
        var summary = await recorder.CompleteAsync(ct);

        Assert.Equal(sessionId, summary.SessionId);
        Assert.Equal(1, summary.Connections);
        Assert.Equal(1, summary.DecryptedConnections);
        Assert.Equal(1, summary.Exchanges);

        var exchange = Assert.Single(await QueryExchangesAsync(host, sessionId, ct));
        Assert.Equal(ExchangeOrigin.Proxy, exchange.Origin);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/secure", exchange.Request.Path);
        Assert.NotNull(exchange.Response);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("hello", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));
    }

    [Fact]
    public async Task Recorder_IgnoresUnknownConnectionAndDuplicateClose()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        var sessionId = await recorder.OpenSessionAsync("proxy-boundary", ct);

        // 未登记连接直接上报明文/关闭：忽略且不抛异常。
        await recorder.OnPlaintextAsync(999, PacketDirection.Outbound, "GET / HTTP/1.1\r\n\r\n"u8.ToArray(), ct);
        await recorder.OnConnectionClosedAsync(999, ct);

        await recorder.OnConnectionOpenedAsync(
            new ProxyPlaintextConnection(1, "example.test", 80, Decrypted: false, DateTimeOffset.UtcNow),
            ct);
        await recorder.OnPlaintextAsync(1, PacketDirection.Outbound, "GET /a HTTP/1.1\r\nHost: example.test\r\n\r\n"u8.ToArray(), ct);
        await recorder.OnConnectionClosedAsync(1, ct);

        // 重复关闭与关闭后的明文均被忽略。
        await recorder.OnConnectionClosedAsync(1, ct);
        await recorder.OnPlaintextAsync(1, PacketDirection.Outbound, "GET /late HTTP/1.1\r\n\r\n"u8.ToArray(), ct);

        // 三次握手（3）+ 一个数据段（1）+ 四次挥手（3）。
        Assert.Equal(7, await host.Store.CountPacketsAsync(sessionId, ct));
        var summary = await recorder.CompleteAsync(ct);
        Assert.Equal(7, summary.Packets);
        Assert.Equal(1, summary.Connections);
        Assert.Equal(1, summary.Exchanges);

        // 重复收尾幂等。
        Assert.Equal(summary, await recorder.CompleteAsync(ct));
    }

    [Fact]
    public async Task Recorder_AutoOpensSessionOnFirstConnection()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        Assert.Equal(0, recorder.SessionId);

        await recorder.OnConnectionOpenedAsync(
            new ProxyPlaintextConnection(1, "example.test", 80, Decrypted: false, DateTimeOffset.UtcNow),
            ct);
        await recorder.OnPlaintextAsync(1, PacketDirection.Outbound, "GET /auto HTTP/1.1\r\nHost: example.test\r\n\r\n"u8.ToArray(), ct);
        await recorder.OnConnectionClosedAsync(1, ct);
        var summary = await recorder.CompleteAsync(ct);

        Assert.True(summary.SessionId > 0);
        Assert.Equal(1, summary.Connections);
        var session = Assert.Single(await host.Store.ListSessionsAsync(ct));
        Assert.Equal(summary.SessionId, session.Id);
        Assert.Equal(CaptureMode.Proxy, session.Mode);
        Assert.StartsWith("proxy-", session.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recorder_CallbackFailure_DoesNotBlockForwarding()
    {
        var ct = TestContext.Current.CancellationToken;
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        var upstreamPort = ((IPEndPoint)upstream.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstream.AcceptTcpClientAsync(ct);
            var stream = accepted.GetStream();
            await ReadHeaderAsync(stream, ct);
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"),
                ct);
            await stream.FlushAsync(ct);
        }, ct);

        using var proxy = new HttpProxyServer(plaintext: new ThrowingSink());
        await proxy.StartAsync(NewOptions(), ct);
        var response = await SendThroughProxyAsync(
            proxy.Snapshot().Port,
            $"GET http://127.0.0.1:{upstreamPort}/ok HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\nConnection: close\r\n\r\n",
            ct);

        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        Assert.Contains("ok", response, StringComparison.Ordinal);
        await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task ProxyService_OpensAndCompletesRecordingSession()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        using var server = new HttpProxyServer(plaintext: recorder);
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-record-service-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens Proxy Record Test CA"));
        using var service = new ProxyService(server, ca, new NoopSystemProxy(), recorder: recorder);

        var started = await service.StartAsync(NewOptions(), ct);
        Assert.True(started.Running);
        Assert.True(recorder.SessionId > 0);
        Assert.Null(started.Recording);

        await service.StopAsync(ct);
        var status = await service.GetStatusAsync();
        Assert.False(status.Running);
        Assert.NotNull(status.Recording);
        Assert.Equal(recorder.SessionId, status.Recording!.SessionId);
        var session = await host.Store.GetSessionAsync(recorder.SessionId, ct);
        Assert.NotNull(session);
        Assert.Equal(SessionState.Closed, session!.State);
        Assert.Equal(CaptureMode.Proxy, session.Mode);
    }

    [Fact]
    public async Task ProxyService_Stop_FlushesExchangePumpBeforeSummary()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        await using var pump = new ExchangeBatchPump(recorder);
        using var server = new HttpProxyServer(plaintext: recorder, exchanges: pump);
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-pump-service-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens Proxy Pump Test CA"));
        using var service = new ProxyService(server, ca, new NoopSystemProxy(), recorder: recorder, pump: pump);

        await service.StartAsync(NewOptions(), ct);
        var now = DateTimeOffset.UtcNow;
        await pump.OnExchangesAsync(
            1,
            [new Exchange
            {
                Protocol = "http/2",
                Origin = ExchangeOrigin.Proxy,
                Request = new HttpRequestData("GET", "https", "h2.test", "/", string.Empty, "2.0", new HttpHeaders(), BodyPayload.Empty, now),
            }],
            ct);
        // 未满一批（默认 64 条）：仍缓冲在 pump 中，尚未提交给记录器。
        Assert.Equal(1, pump.PendingCount);
        Assert.Equal(0, pump.Submitted);

        await service.StopAsync(ct);
        var status = await service.GetStatusAsync();
        Assert.NotNull(status.Recording);
        Assert.Equal(1, status.Recording!.Http2Exchanges);
        Assert.Equal(0, pump.PendingCount);
        Assert.Equal(1, pump.Submitted);
    }

    [Fact]
    public async Task Recorder_IExchangeSink_CountsBatchesAndWebSocketMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        await recorder.OpenSessionAsync("proxy-sink-batch", ct);
        var now = DateTimeOffset.UtcNow;
        await recorder.OnConnectionOpenedAsync(new ProxyPlaintextConnection(1, "h2.test", 443, Decrypted: true, now, Http2: true), ct);

        IExchangeSink sink = recorder;
        Assert.Equal(64, sink.BatchSize);
        Assert.Equal(TimeSpan.FromMilliseconds(200), sink.FlushInterval);

        var exchange = new Exchange
        {
            Protocol = "http/2",
            Origin = ExchangeOrigin.Proxy,
            Request = new HttpRequestData("GET", "https", "h2.test", "/", string.Empty, "2.0", new HttpHeaders(), BodyPayload.Empty, now),
        };
        var message = new WebSocketMessage(WebSocketOpCode.Text, "{}"u8.ToArray(), 1, now, now);
        await sink.SubmitAsync([exchange, exchange], ct);
        await sink.SubmitAsync([], ct);
        await sink.SubmitWebSocketMessagesAsync(1, [message, message, message], ct);
        await sink.SubmitWebSocketMessagesAsync(1, [], ct);

        var summary = await recorder.CompleteAsync(ct);
        Assert.Equal(1, summary.Http2Connections);
        Assert.Equal(2, summary.Http2Exchanges);
        Assert.Equal(3, summary.WebSocketMessages);
        Assert.Equal(0, summary.Exchanges);
    }

    [Fact]
    public async Task Mitm_Http2_ParsesFramesAndRecordsExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-record-h2-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens H2 Record Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = upstreamCert,
                    ApplicationProtocols = [SslApplicationProtocol.Http2],
                },
                ct);
            var negotiated = tls.NegotiatedApplicationProtocol;
            var seen = await ReadUntilAsync(tls, "hello"u8.ToArray(), ct);
            var response = JoinBytes(
                H2Frame(0x4, 0, 0, []),
                H2Frame(0x1, 0x4, 1, JoinBytes([0x88], H2Literal("content-type", "text/plain"))),
                H2Frame(0x0, 0x1, 1, "h2-ok"u8.ToArray()));
            await tls.WriteAsync(response, ct);
            await tls.FlushAsync(ct);
            return (Negotiated: negotiated, Seen: Encoding.ASCII.GetString(seen));
        }, ct);

        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        using var proxy = new HttpProxyServer(certificates: ca, plaintext: recorder, exchanges: recorder);
        var sessionId = await recorder.OpenSessionAsync("proxy-mitm-h2", ct);
        await proxy.StartAsync(NewOptions(enableHttpsInterception: true), ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var raw = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await raw.FlushAsync(ct);
        var header = Encoding.ASCII.GetString(await ReadUntilAsync(raw, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", header, StringComparison.Ordinal);

#pragma warning disable CA5359 // 测试客户端只需确认代理完成了证书签发与握手，信任链由 CA 单测覆盖。
        using var clientTls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        await clientTls.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions
            {
                TargetHost = "127.0.0.1",
                ApplicationProtocols = [SslApplicationProtocol.Http2],
            },
            ct);
        Assert.Equal(SslApplicationProtocol.Http2, clientTls.NegotiatedApplicationProtocol);

        var request = JoinBytes(
            "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray(),
            H2Frame(0x4, 0, 0, []),
            H2Frame(0x1, 0x4, 1, JoinBytes([0x82, 0x87], H2Literal(":path", "/h2?x=1"), H2Literal(":authority", "127.0.0.1"))),
            H2Frame(0x0, 0x1, 1, "hello"u8.ToArray()));
        await clientTls.WriteAsync(request, ct);
        await clientTls.FlushAsync(ct);
        var responseBytes = await ReadUntilAsync(clientTls, "h2-ok"u8.ToArray(), ct);
        Assert.Contains("h2-ok", Encoding.ASCII.GetString(responseBytes), StringComparison.Ordinal);

        var upstreamResult = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal(SslApplicationProtocol.Http2, upstreamResult.Negotiated);
        Assert.Contains("hello", upstreamResult.Seen, StringComparison.Ordinal);

        client.Dispose();
        await proxy.StopAsync(ct);
        var summary = await recorder.CompleteAsync(ct);

        Assert.Equal(sessionId, summary.SessionId);
        Assert.Equal(1, summary.Connections);
        Assert.Equal(1, summary.DecryptedConnections);
        Assert.Equal(1, summary.Http2Connections);
        Assert.Equal(1, summary.Http2Exchanges);
        Assert.Equal(1, summary.Exchanges);

        var exchange = Assert.Single(await QueryExchangesAsync(host, sessionId, ct));
        Assert.Equal(ExchangeOrigin.Proxy, exchange.Origin);
        Assert.Equal("http/2", exchange.Protocol);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/h2", exchange.Request.Path);
        Assert.Equal("x=1", exchange.Request.QueryString);
        Assert.Equal("127.0.0.1", exchange.Request.Host);
        Assert.NotNull(exchange.Response);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("h2-ok", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));
    }

    [Fact]
    public async Task Mitm_ClientWithoutAlpn_UpstreamNegotiatesHttp11_StillRelays()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-mitm-alpn-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens ALPN Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = upstreamCert,
                    ApplicationProtocols = [SslApplicationProtocol.Http11],
                },
                ct);
            var negotiated = tls.NegotiatedApplicationProtocol;
            await ReadHeaderAsync(tls, ct);
            await tls.WriteAsync(
                Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"),
                ct);
            await tls.FlushAsync(ct);
            return negotiated;
        }, ct);

        using var proxy = new HttpProxyServer(certificates: ca);
        await proxy.StartAsync(NewOptions(enableHttpsInterception: true), ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var raw = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await raw.FlushAsync(ct);
        var header = Encoding.ASCII.GetString(await ReadUntilAsync(raw, "\r\n\r\n"u8.ToArray(), ct));
        Assert.StartsWith("HTTP/1.1 200 Connection Established", header, StringComparison.Ordinal);

#pragma warning disable CA5359 // 测试客户端只需确认代理完成了证书签发与握手，信任链由 CA 单测覆盖。
        using var clientTls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        // 不传 ApplicationProtocols：模拟老客户端（客户端未协商 ALPN，代理按 HTTP/1.1 与上游对齐）。
        await clientTls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1" }, ct);
        await clientTls.WriteAsync(
            Encoding.ASCII.GetBytes("GET /legacy HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
            ct);
        await clientTls.FlushAsync(ct);
        var response = Encoding.ASCII.GetString(await ReadToEndAsync(clientTls, ct));

        Assert.Contains("200 OK", response, StringComparison.Ordinal);
        Assert.Contains("ok", response, StringComparison.Ordinal);
        Assert.Equal(SslApplicationProtocol.Http11, await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct));
        client.Dispose();
        await proxy.StopAsync(ct);
    }

    [Fact]
    public async Task Recorder_CountsHttp2ConnectionsAndExchanges()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        using var recorder = new ProxySessionRecorder(host.Store, host.Pool, host.Pipeline, host.Flows);
        var sessionId = await recorder.OpenSessionAsync("proxy-h2-count", ct);
        var now = DateTimeOffset.UtcNow;
        await recorder.OnConnectionOpenedAsync(new ProxyPlaintextConnection(1, "h2.test", 443, Decrypted: true, now, Http2: true), ct);

        var exchange = new Exchange
        {
            Protocol = "http/2",
            Origin = ExchangeOrigin.Proxy,
            Request = new HttpRequestData(
                "GET",
                "https",
                "h2.test",
                "/",
                string.Empty,
                "2.0",
                new HttpHeaders(),
                BodyPayload.Empty,
                now),
        };
        await recorder.OnExchangesAsync(1, [exchange, exchange], ct);
        await recorder.OnExchangesAsync(1, [], ct);
        await recorder.OnExchangesAsync(1, [exchange], ct);
        await recorder.OnConnectionClosedAsync(1, ct);

        var summary = await recorder.CompleteAsync(ct);
        Assert.Equal(sessionId, summary.SessionId);
        Assert.Equal(1, summary.Connections);
        Assert.Equal(1, summary.DecryptedConnections);
        Assert.Equal(1, summary.Http2Connections);
        Assert.Equal(3, summary.Http2Exchanges);
        Assert.Equal(0, summary.Exchanges);
    }

    [Fact]
    public async Task Mitm_Http2_WithOnlyExchangeSink_StillParsesFrames()
    {
        var ct = TestContext.Current.CancellationToken;
        var storeDir = Path.Combine(Path.GetTempPath(), "netlens-tests", $"proxy-h2-sink-{Guid.NewGuid():N}");
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: storeDir, CommonName: "NetLens H2 Sink Test CA"));
        await ca.EnsureRootAsync(ct);
        using var upstreamCert = ca.IssueHostCertificate("127.0.0.1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var accepted = await upstreamListener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(accepted.GetStream());
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = upstreamCert,
                    ApplicationProtocols = [SslApplicationProtocol.Http2],
                },
                ct);
            await ReadUntilAsync(tls, "ping"u8.ToArray(), ct);
            await tls.WriteAsync(
                JoinBytes(
                    H2Frame(0x1, 0x4, 1, [0x88]), // HEADERS END_HEADERS
                    H2Frame(0x0, 0x1, 1, "pong"u8.ToArray())),
                ct);
            await tls.FlushAsync(ct);
        }, ct);

        var sink = new RecordingExchangeSink();
        using var proxy = new HttpProxyServer(certificates: ca, exchanges: sink);
        await proxy.StartAsync(NewOptions(enableHttpsInterception: true), ct);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Snapshot().Port, ct);
        var raw = client.GetStream();
        var connect = $"CONNECT 127.0.0.1:{upstreamPort} HTTP/1.1\r\nHost: 127.0.0.1:{upstreamPort}\r\n\r\n";
        await raw.WriteAsync(Encoding.ASCII.GetBytes(connect), ct);
        await raw.FlushAsync(ct);
        _ = await ReadUntilAsync(raw, "\r\n\r\n"u8.ToArray(), ct);

#pragma warning disable CA5359 // 测试客户端只需确认代理完成了证书签发与握手，信任链由 CA 单测覆盖。
        using var clientTls = new SslStream(raw, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        await clientTls.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions
            {
                TargetHost = "127.0.0.1",
                ApplicationProtocols = [SslApplicationProtocol.Http2],
            },
            ct);
        await clientTls.WriteAsync(
            JoinBytes(
                "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray(),
                H2Frame(0x1, 0x4, 1, JoinBytes([0x82, 0x87], H2Literal(":path", "/ping"), H2Literal(":authority", "127.0.0.1"))),
                H2Frame(0x0, 0x1, 1, "ping"u8.ToArray())),
            ct);
        await clientTls.FlushAsync(ct);
        _ = await ReadUntilAsync(clientTls, "pong"u8.ToArray(), ct);

        await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        client.Dispose();
        await proxy.StopAsync(ct);

        var exchange = Assert.Single(sink.Exchanges);
        Assert.Equal("http/2", exchange.Protocol);
        Assert.Equal("GET", exchange.Request.Method);
        Assert.Equal("/ping", exchange.Request.Path);
        Assert.Equal(200, exchange.Response!.StatusCode);
        Assert.Equal("pong", Encoding.UTF8.GetString(exchange.Response.Body.Raw.Span));
        Assert.Equal(1, sink.Connections);
    }

    private static ProxyOptions NewOptions(bool enableHttpsInterception = false) => new()
    {
        ListenAddress = "127.0.0.1",
        Port = 0,
        EnableHttpsInterception = enableHttpsInterception,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        IdleTimeout = TimeSpan.FromSeconds(5),
    };

    private static async Task<List<Exchange>> QueryExchangesAsync(TestHost host, long sessionId, CancellationToken ct)
    {
        var list = new List<Exchange>();
        await foreach (var exchange in host.Query.QueryExchangesAsync(new ExchangeQuery(sessionId), ct))
        {
            list.Add(exchange);
        }

        return list;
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

    private static async Task<string> ReadHeaderAsync(Stream stream, CancellationToken ct)
    {
        var header = await ReadUntilAsync(stream, "\r\n\r\n"u8.ToArray(), ct);
        return Encoding.ASCII.GetString(header);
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

    /// <summary>仅事务观测的假接收器：记录收到的 HTTP/2 事务与连接数。</summary>
    private sealed class RecordingExchangeSink : IProxyExchangeSink
    {
        public List<Exchange> Exchanges { get; } = [];

        public int Connections { get; private set; }

        public ValueTask OnExchangesAsync(long connectionId, IReadOnlyList<Exchange> exchanges, CancellationToken ct)
        {
            Connections++;
            Exchanges.AddRange(exchanges);
            return ValueTask.CompletedTask;
        }
    }

    private static byte[] H2Frame(byte type, byte flags, int streamId, byte[] payload)
    {
        var frame = new byte[9 + payload.Length];
        frame[0] = (byte)(payload.Length >> 16);
        frame[1] = (byte)(payload.Length >> 8);
        frame[2] = (byte)payload.Length;
        frame[3] = type;
        frame[4] = flags;
        frame[5] = (byte)((streamId >> 24) & 0x7f);
        frame[6] = (byte)(streamId >> 16);
        frame[7] = (byte)(streamId >> 8);
        frame[8] = (byte)streamId;
        payload.CopyTo(frame, 9);
        return frame;
    }

    private static byte[] H2Literal(string name, string value)
    {
        var nameBytes = Encoding.ASCII.GetBytes(name);
        var valueBytes = Encoding.ASCII.GetBytes(value);
        var result = new List<byte> { 0x00, (byte)nameBytes.Length };
        result.AddRange(nameBytes);
        result.Add((byte)valueBytes.Length);
        result.AddRange(valueBytes);
        return [.. result];
    }

    private static byte[] JoinBytes(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
        {
            length += part.Length;
        }

        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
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

    private sealed class ThrowingSink : IProxyPlaintextSink
    {
        public ValueTask OnConnectionOpenedAsync(ProxyPlaintextConnection connection, CancellationToken ct) =>
            ValueTask.FromException(new InvalidOperationException("sink-open"));

        public ValueTask OnPlaintextAsync(long connectionId, PacketDirection direction, ReadOnlyMemory<byte> data, CancellationToken ct) =>
            ValueTask.FromException(new InvalidOperationException("sink-data"));

        public ValueTask OnConnectionClosedAsync(long connectionId, CancellationToken ct) =>
            ValueTask.FromException(new InvalidOperationException("sink-close"));
    }

    private sealed class NoopSystemProxy : ISystemProxy
    {
        public Task<SystemProxyState> GetStateAsync(CancellationToken ct) => Task.FromResult(new SystemProxyState(false));

        public Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct) =>
            Task.FromResult(new SystemProxySnapshot(null, false, DateTimeOffset.UtcNow));

        public Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct) => Task.CompletedTask;
    }
}
