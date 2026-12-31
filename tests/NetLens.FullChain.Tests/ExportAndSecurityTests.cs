namespace NetLens.FullChain.Tests;

using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Errors;
using NetLens.Services.LocalServices;
using Xunit;

/// <summary>
/// 导出与本地服务安全：导出内容正确性与敏感头脱敏、失败不留临时文件；本地 API / MCP 的 Token 日志脱敏、
/// 非法方法 / 路径 / 报文与超限正文的拒绝；回环监听器释放后端口可立即重绑。
/// </summary>
public sealed class ExportAndSecurityTests
{
    [Fact]
    public async Task Export_AllFormats_PreserveContent_RedactSecrets_AndReimportMatches()
    {
        using var cli = new CliSession();
        var ct = TestContext.Current.CancellationToken;
        const string secretToken = "Bearer super-secret-token-123";
        const string secretCookie = "sid=topsecret-cookie";
        var requestText = $"GET /secret HTTP/1.1\r\nHost: example.com\r\nAuthorization: {secretToken}\r\nCookie: {secretCookie}\r\n\r\n";
        var requestBytes = Encoding.ASCII.GetBytes(requestText);
        var responseText = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok";
        var requestFrame = FullChainData.TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], 12345, 80, 1000, 0, 0x18, requestBytes);
        var responseFrame = FullChainData.TcpFrame([10, 0, 0, 2], [10, 0, 0, 1], 80, 12345, 5000, 1000 + (uint)requestBytes.Length, 0x18, Encoding.ASCII.GetBytes(responseText));
        var start = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var pcap = cli.Workspace.WriteFile("secret.pcap", FullChainData.BuildPcap([(start, requestFrame), (start.AddMilliseconds(12), responseFrame)]));
        var import = await cli.RunAsync("import", pcap, "--name", "secret");
        Assert.True(import.Exit == 0, import.Err);
        Assert.Contains("Packets: 2", import.Out);

        var pcapngPath = cli.Workspace.FilePath("nested/out.pcapng");
        var harPath = cli.Workspace.FilePath("out.har");
        var jsonPath = cli.Workspace.FilePath("out.json");
        var csvPath = cli.Workspace.FilePath("out.csv");
        var curlPath = cli.Workspace.FilePath("out.sh");
        var mdPath = cli.Workspace.FilePath("out.md");
        foreach (var (path, format) in new[]
                 {
                     (pcapngPath, (string?)null), (harPath, null), (jsonPath, "json"), (csvPath, "csv"), (curlPath, "curl"), (mdPath, "md"),
                 })
        {
            var args = format is null ? new[] { "export", "1", path } : ["export", "1", path, "--format", format];
            var exported = await cli.RunAsync(args);
            Assert.True(exported.Exit == 0, $"export {format ?? "pcapng"} failed: {exported.Err}");
            Assert.True(new FileInfo(path).Length > 0, $"export {path} should not be empty");
        }

        // curl 与 Markdown 必须脱敏 Authorization / Cookie，原值不得落盘。
        var curlText = await File.ReadAllTextAsync(curlPath, ct);
        Assert.Contains("curl", curlText, StringComparison.Ordinal);
        Assert.Contains("<已脱敏>", curlText, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-token-123", curlText, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret-cookie", curlText, StringComparison.Ordinal);

        var mdText = await File.ReadAllTextAsync(mdPath, ct);
        Assert.Contains("NetLens", mdText, StringComparison.Ordinal);
        Assert.Contains("<已脱敏>", mdText, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-token-123", mdText, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret-cookie", mdText, StringComparison.Ordinal);

        using (var har = JsonDocument.Parse(await File.ReadAllTextAsync(harPath, ct)))
        {
            Assert.Equal("1.2", har.RootElement.GetProperty("log").GetProperty("version").GetString());
            Assert.Contains("example.com", har.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath, ct)))
        {
            Assert.Equal(2, json.RootElement.GetProperty("packetCount").GetInt32());
        }

        var csvLines = await File.ReadAllLinesAsync(csvPath, ct);
        Assert.True(csvLines.Length >= 3, $"csv should have header + 2 rows, got {csvLines.Length} lines");
        Assert.StartsWith("sequence,", csvLines[0], StringComparison.Ordinal);

        // 导出为 pcapng 后回导：包数保持一致。
        var reimport = await cli.RunAsync("import", pcapngPath, "--name", "reimport");
        Assert.True(reimport.Exit == 0, reimport.Err);
        Assert.Contains("Packets: 2", reimport.Out);

        // 导出到已存在目录 / 不存在会话：结构化失败，且不遗留 .tmp 临时文件。
        var dirTarget = cli.Workspace.FilePath("target-dir");
        Directory.CreateDirectory(dirTarget);
        var toDir = await cli.RunAsync("export", "1", dirTarget, "--format", "json");
        Assert.Equal(1, toDir.Exit);
        Assert.NotEmpty(toDir.Err);
        Assert.False(File.Exists(dirTarget + ".tmp"), "failed export should clean its temp file");

        var missing = await cli.RunAsync("export", "999", cli.Workspace.FilePath("missing.json"), "--format", "json");
        Assert.Equal(1, missing.Exit);
        Assert.NotEmpty(missing.Err);
    }

    [Fact]
    public async Task LocalApi_QueryToken_IsAccepted_ButNeverLogged_AndInvalidRequestsAreRejected()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var token = api.GenerateToken();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var ct = TestContext.Current.CancellationToken;

        var body = await http.GetStringAsync($"http://127.0.0.1:{port}/api/v1/health?token={token}", ct);
        Assert.Contains("\"status\":\"ok\"", body, StringComparison.Ordinal);

        // 查询串里的 Token 只用于鉴权，不得进入请求日志。
        var logs = api.SnapshotLogs();
        var entry = Assert.Single(logs);
        Assert.Equal("/api/v1/health", entry.Path);
        Assert.DoesNotContain(token, entry.Path, StringComparison.Ordinal);
        Assert.DoesNotContain("token", entry.Path, StringComparison.OrdinalIgnoreCase);

        var wrong = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health?token={new string('0', token.Length)}", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var notFound = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health/../../admin?token={token}", ct);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        var method = await http.PostAsync($"http://127.0.0.1:{port}/api/v1/health", new StringContent("{}", Encoding.UTF8, "application/json"), ct);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, method.StatusCode);

        var badPort = Assert.Throws<NetLensException>(() => api.Start(80));
        Assert.Equal("api.invalid_port", badPort.Code);
        var already = Assert.Throws<NetLensException>(() => api.Start(0));
        Assert.Equal("api.already_running", already.Code);
    }

    [Fact]
    public async Task Mcp_MalformedJsonAndOversizedBody_ReturnJsonRpcErrors_AndStayHealthy()
    {
        using var mcp = new McpServerService();
        var port = mcp.Start(0);
        var endpoint = $"http://127.0.0.1:{port}/mcp";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var ct = TestContext.Current.CancellationToken;

        async Task<string> PostAsync(string body)
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(endpoint, content, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(ct);
        }

        Assert.Contains("-32700", await PostAsync("{not-json"), StringComparison.Ordinal);
        Assert.Contains("-32600", await PostAsync("[1,2,3]"), StringComparison.Ordinal);
        Assert.Contains("-32600", await PostAsync("{\"jsonrpc\":\"2.0\",\"id\":1}"), StringComparison.Ordinal);
        Assert.Contains("-32601", await PostAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"shutdown\"}"), StringComparison.Ordinal);
        Assert.Contains("-32602", await PostAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{}}"), StringComparison.Ordinal);
        Assert.Contains(
            "\"isError\":true",
            await PostAsync("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_run_tool\",\"arguments\":{\"toolId\":\"base64\"}}}"),
            StringComparison.Ordinal);

        // 超过 256 KB 正文上限：回环监听器直接 413，不进入 JSON 解析。
        var raw = await SendRawAsync(port, $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: {300 * 1024}\r\n\r\n", ct);
        Assert.StartsWith("HTTP/1.1 413", raw, StringComparison.Ordinal);

        Assert.Contains("\"result\"", await PostAsync("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"ping\"}"), StringComparison.Ordinal);
        Assert.True(mcp.IsRunning);
    }

    [Fact]
    public async Task LoopbackHttp_DisposeReleasesPort_AndRepeatedCyclesDoNotLeak()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var cycle = 0; cycle < 8; cycle++)
        {
            int port;
            using (var api = new LocalApiService())
            {
                port = api.Start(0);
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                var body = await http.GetStringAsync($"http://127.0.0.1:{port}/api/v1/health", ct);
                Assert.Contains("\"status\":\"ok\"", body, StringComparison.Ordinal);
            }

            // Dispose 后端口必须立即释放：新监听器可在同一端口重新启动。
            using var rebound = new LocalApiService();
            Assert.Equal(port, rebound.Start(port));
            Assert.True(rebound.IsRunning);
            rebound.Stop();
            Assert.False(rebound.IsRunning);
        }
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
