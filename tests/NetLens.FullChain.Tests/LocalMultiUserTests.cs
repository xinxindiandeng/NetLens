namespace NetLens.FullChain.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetLens.Services.LocalServices;
using Xunit;

/// <summary>
/// 本地多用户并发用例：多个本地客户端同时访问本地 API / MCP 回环服务、并发轮换 Token、恶意/超限请求隔离与停止重启。
/// </summary>
public sealed class LocalMultiUserTests
{
    [Fact]
    public async Task LocalApi_ManyConcurrentClients_MixedEndpointsAndAuthSources_AllCorrectAndLogsBounded()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var token = api.GenerateToken();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var ct = TestContext.Current.CancellationToken;
        var started = Stopwatch.GetTimestamp();

        var outcomes = new ConcurrentBag<(int Expected, int Actual, string Body)>();
        var tasks = Enumerable.Range(0, 24).Select(async user =>
        {
            for (var i = 0; i < 8; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Route(user, i, port));
                switch (i % 4)
                {
                    case 0:
                        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
                        break;
                    case 1:
                        request.Headers.TryAddWithoutValidation("X-Api-Token", token);
                        break;
                    case 2:
                        request.Headers.TryAddWithoutValidation("Authorization", "Bearer wrong-token");
                        break;
                    default:
                        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
                        break;
                }

                using var response = await http.SendAsync(request, ct).ConfigureAwait(true);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
                var expected = (i % 4 == 2) ? 401 : Route(user, i, port).Contains("/nope", StringComparison.Ordinal) ? 404 : 200;
                outcomes.Add((expected, (int)response.StatusCode, body));
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(true);

        Assert.Equal(24 * 8, outcomes.Count);
        Assert.All(outcomes, static outcome => Assert.Equal(outcome.Expected, outcome.Actual));
        Assert.Contains(outcomes, static outcome => outcome.Actual == 200 && outcome.Body.Contains("\"status\":\"ok\"", StringComparison.Ordinal));
        Assert.Contains(outcomes, static outcome => outcome.Actual == 200 && outcome.Body.Contains("\"count\":37", StringComparison.Ordinal));
        Assert.Contains(outcomes, static outcome => outcome.Actual == 200 && outcome.Body.Contains("\"version\":", StringComparison.Ordinal));

        var logs = api.SnapshotLogs();
        Assert.InRange(logs.Count, 1, 50);
        Assert.All(logs, entry =>
        {
            Assert.DoesNotContain(token, entry.Path, StringComparison.Ordinal);
            Assert.DoesNotContain('?', entry.Path);
            Assert.DoesNotContain("token", entry.Path, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(logs, static entry => Assert.True(entry.StatusCode is 200 or 401 or 404));

        // 401/404 因完成更快可能早于最后 50 条窗口：清空后单独发一条未授权请求验证日志语义。
        api.ClearLogs();
        using (var unauthorized = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/health"))
        {
            unauthorized.Headers.TryAddWithoutValidation("Authorization", "Bearer wrong-token");
            using var response = await http.SendAsync(unauthorized, ct).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var single = Assert.Single(api.SnapshotLogs());
        Assert.Equal(401, single.StatusCode);
        Assert.Equal("/api/v1/health", single.Path);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30), "concurrent local API clients took too long");
        Assert.True(api.IsRunning);
    }

    [Fact]
    public async Task LocalApi_TokenRotationUnderConcurrency_InvalidatesOldTokenImmediately_WithoutSecretLeaks()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var first = api.GenerateToken();
        Assert.Equal(48, first.Length);
        Assert.All(first, static ch => Assert.True(char.IsAsciiHexDigitLower(ch) || char.IsAsciiDigit(ch)));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var ct = TestContext.Current.CancellationToken;

        var users = Enumerable.Range(0, 12).Select(async _ =>
        {
            var statuses = new List<int>(6);
            for (var i = 0; i < 6; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/health");
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {first}");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(true);
                statuses.Add((int)response.StatusCode);
            }

            return statuses;
        }).ToArray();

        var second = api.GenerateToken();
        Assert.NotEqual(first, second);
        var all = await Task.WhenAll(users).ConfigureAwait(true);
        Assert.All(all, statuses => Assert.All(statuses, code => Assert.True(code is 200 or 401, $"unexpected status {code}")));

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, port, first, ct).ConfigureAwait(true));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, port, second, ct).ConfigureAwait(true));

        // 高并发轮换 Token：每个 Token 均唯一且不可在日志/示例/错误响应里回显
        var issued = new ConcurrentBag<string>();
        Parallel.For(0, 32, _ => issued.Add(api.GenerateToken()));
        Assert.Equal(32, issued.Distinct(StringComparer.Ordinal).Count());
        var latest = api.GenerateToken();
        api.ClearLogs();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, port, latest, ct).ConfigureAwait(true));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, port, second, ct).ConfigureAwait(true));

        var logs = api.SnapshotLogs();
        Assert.Contains(logs, static entry => entry.StatusCode == 200);
        Assert.DoesNotContain(logs, entry => entry.Path.Contains(latest, StringComparison.Ordinal) || entry.Path.Contains(second, StringComparison.Ordinal));
        Assert.DoesNotContain(latest, api.BuildExample("python"), StringComparison.Ordinal);
        Assert.DoesNotContain(latest, api.BuildExample("csharp"), StringComparison.Ordinal);
        Assert.True(api.HasToken);
        api.ClearToken();
        Assert.False(api.HasToken);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, port, null, ct).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoopbackHttp_RejectsOversizedMalformedRequests_AndSlowClientDoesNotBlockOthers()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var ct = TestContext.Current.CancellationToken;

        var hugeHeader = await SendRawAsync(port, "GET /api/v1/health HTTP/1.1\r\nX-Pad: " + new string('A', 17_000) + "\r\n\r\n", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 413", hugeHeader, StringComparison.Ordinal);

        var hugeBody = await SendRawAsync(port, "POST /api/v1/health HTTP/1.1\r\nContent-Length: 262145\r\n\r\n", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 413", hugeBody, StringComparison.Ordinal);

        var malformed = await SendRawAsync(port, "BADREQUEST\r\n\r\n", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 400", malformed, StringComparison.Ordinal);

        var badLength = await SendRawAsync(port, "GET /api/v1/health HTTP/1.1\r\nContent-Length: nope\r\n\r\n", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 400", badLength, StringComparison.Ordinal);

        var post = await SendRawAsync(port, "POST /api/v1/health HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 405", post, StringComparison.Ordinal);

        // 慢客户端只发送了半截请求头并保持连接：另一个完整请求仍应立即得到 200。
        using var slow = new TcpClient();
        await slow.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(true);
        var slowStream = slow.GetStream();
        await slowStream.WriteAsync(Encoding.ASCII.GetBytes("GET /api/v1/health HTTP/1.1\r\nHost: 127"), ct).ConfigureAwait(true);
        await slowStream.FlushAsync(ct).ConfigureAwait(true);

        var healthy = await SendRawAsync(port, "GET /api/v1/health HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n", ct).ConfigureAwait(true);
        Assert.StartsWith("HTTP/1.1 200", healthy, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", healthy, StringComparison.Ordinal);
        Assert.True(api.IsRunning);
    }

    [Fact]
    public async Task Mcp_ConcurrentClients_MixedJsonRpcCalls_ResponsesIsolatedAndCorrect()
    {
        using var mcp = new McpServerService();
        var port = mcp.Start(0);
        var endpoint = $"http://127.0.0.1:{port}/mcp";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var ct = TestContext.Current.CancellationToken;

        var tasks = Enumerable.Range(0, 16).Select(async client =>
        {
            for (var i = 0; i < 8; i++)
            {
                var id = client * 100 + i + 1;
                var (body, expected) = (i % 5) switch
                {
                    0 => ($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"initialize\",\"params\":{{}}}}", "\"protocolVersion\":\"2025-03-26\""),
                    1 => ($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"ping\"}}", "\"result\""),
                    2 => ($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"tools/list\"}}", "\"netlens_run_tool\""),
                    3 => ($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"tools/call\",\"params\":{{\"name\":\"netlens_run_tool\",\"arguments\":{{\"toolId\":\"base64\",\"input\":\"aGVsbG8=\"}}}}}}", "hello"),
                    _ => ($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"tools/call\",\"params\":{{\"name\":\"netlens_run_tool\",\"arguments\":{{\"toolId\":\"nope\",\"input\":\"x\"}}}}}}", "\"isError\":true"),
                };

                using var content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await http.PostAsync(endpoint, content, ct).ConfigureAwait(true);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
                Assert.Contains(expected, text, StringComparison.Ordinal);
                Assert.Contains($"\"id\":{id}", text, StringComparison.Ordinal);

                using var doc = JsonDocument.Parse(text);
                Assert.Equal(id, doc.RootElement.GetProperty("id").GetInt32());
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(true);
        Assert.True(mcp.IsRunning);
    }

    [Fact]
    public async Task Mcp_RejectsWriteMethodsAndUnknownPaths_AndOnlyExposesReadOnlyTools()
    {
        using var mcp = new McpServerService();
        var port = mcp.Start(0);
        var endpoint = $"http://127.0.0.1:{port}/mcp";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var ct = TestContext.Current.CancellationToken;

        var get = await http.GetAsync(endpoint, ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
        var put = await http.PutAsync(endpoint, new StringContent("{}", Encoding.UTF8, "application/json"), ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, put.StatusCode);
        var delete = await http.DeleteAsync(endpoint, ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
        var other = await http.PostAsync($"http://127.0.0.1:{port}/api/v1/packets", new StringContent("{}", Encoding.UTF8, "application/json"), ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);

        var tools = await http.PostAsync(
            endpoint,
            new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"),
            ct).ConfigureAwait(true);
        var toolsText = await tools.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
        using var doc = JsonDocument.Parse(toolsText);
        var names = doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .ToArray();
        Assert.Equal(["netlens_health", "netlens_tool_catalog", "netlens_run_tool"], names);

        var unknownMethod = await http.PostAsync(
            endpoint,
            new StringContent("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"resources/write\"}", Encoding.UTF8, "application/json"),
            ct).ConfigureAwait(true);
        Assert.Contains("-32601", await unknownMethod.Content.ReadAsStringAsync(ct).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalApiAndMcp_RunSimultaneously_UnderConcurrentLoad_AndRestartCleanly()
    {
        using var api = new LocalApiService();
        using var mcp = new McpServerService();
        var apiPort = api.Start(0);
        var mcpPort = mcp.Start(0);
        Assert.NotEqual(apiPort, mcpPort);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var ct = TestContext.Current.CancellationToken;

        var apiCalls = Enumerable.Range(0, 10).Select(async _ =>
        {
            for (var i = 0; i < 4; i++)
            {
                var text = await http.GetStringAsync($"http://127.0.0.1:{apiPort}/api/v1/tools", ct).ConfigureAwait(true);
                Assert.Contains("\"count\":37", text, StringComparison.Ordinal);
            }
        });
        var mcpCalls = Enumerable.Range(0, 10).Select(async _ =>
        {
            for (var i = 0; i < 4; i++)
            {
                using var content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_health\"}}", Encoding.UTF8, "application/json");
                using var response = await http.PostAsync($"http://127.0.0.1:{mcpPort}/mcp", content, ct).ConfigureAwait(true);
                Assert.Contains("status", await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true), StringComparison.Ordinal);
            }
        });
        await Task.WhenAll(apiCalls.Concat(mcpCalls)).ConfigureAwait(true);

        api.Stop();
        api.Stop();
        mcp.Stop();
        mcp.Stop();
        Assert.False(api.IsRunning);
        Assert.False(mcp.IsRunning);

        var apiPort2 = api.Start(0);
        var mcpPort2 = mcp.Start(0);
        Assert.True(apiPort2 > 0);
        Assert.True(mcpPort2 > 0);
        Assert.Contains("\"status\":\"ok\"", await http.GetStringAsync($"http://127.0.0.1:{apiPort2}/api/v1/health", ct).ConfigureAwait(true), StringComparison.Ordinal);
        api.Stop();
        mcp.Stop();
    }

    [Fact]
    public async Task LoopbackHttp_ConnectionCap_Returns503_AndRecoversAfterClientsClose()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var ct = TestContext.Current.CancellationToken;
        var idle = new List<TcpClient>();
        try
        {
            // 审计 AUD-03：占满 64 个并发连接（只连接不发数据），再多一个请求应得到 503 而不是无限堆积任务。
            for (var i = 0; i < 64; i++)
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(true);
                idle.Add(client);
            }

            var probe = string.Empty;
            var deadline = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(deadline) < TimeSpan.FromSeconds(10))
            {
                probe = await SendRawAsync(port, "GET /api/v1/health HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n", ct).ConfigureAwait(true);
                if (probe.StartsWith("HTTP/1.1 503", StringComparison.Ordinal))
                {
                    break;
                }
            }

            Assert.StartsWith("HTTP/1.1 503", probe, StringComparison.Ordinal);
            Assert.Contains("server_busy", probe, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var client in idle)
            {
                client.Dispose();
            }
        }

        // 空闲连接关闭后槽位释放，服务恢复正常（不遗留 503）。
        var healthy = string.Empty;
        var recovered = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(recovered) < TimeSpan.FromSeconds(15))
        {
            healthy = await SendRawAsync(port, "GET /api/v1/health HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n", ct).ConfigureAwait(true);
            if (!healthy.StartsWith("HTTP/1.1 503", StringComparison.Ordinal))
            {
                break;
            }

            await Task.Delay(30, ct).ConfigureAwait(true);
        }

        Assert.StartsWith("HTTP/1.1 200", healthy, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"ok\"", healthy, StringComparison.Ordinal);
        Assert.True(api.IsRunning);
    }

    private static string Route(int user, int index, int port)
    {
        var path = ((user + index) % 3) switch
        {
            0 => "/api/v1/health",
            1 => "/api/v1/tools",
            _ => index % 5 == 4 ? "/api/v1/nope" : "/api/v1/version",
        };
        return $"http://127.0.0.1:{port}{path}";
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient http, int port, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/health");
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        }

        using var response = await http.SendAsync(request, ct).ConfigureAwait(true);
        return response.StatusCode;
    }

    private static async Task<string> SendRawAsync(int port, string raw, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(true);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(raw), ct).ConfigureAwait(true);
        await stream.FlushAsync(ct).ConfigureAwait(true);
        using var buffer = new MemoryStream();
        var rented = ArrayPool<byte>.Shared.Rent(2048);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(rented, ct).ConfigureAwait(true);
                if (read == 0)
                {
                    break;
                }

                buffer.Write(rented, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
