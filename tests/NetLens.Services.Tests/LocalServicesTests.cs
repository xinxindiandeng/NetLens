namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Services.LocalServices;
using Xunit;

/// <summary>本地 API 与 MCP 服务自检（回环 HTTP 监听、鉴权、请求日志、JSON-RPC 与只读工具）。</summary>
public sealed class LocalServicesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LocalApi_StartsAndServesReadOnlyEndpoints_WithRequestLogs()
    {
        using var api = new LocalApiService();
        Assert.False(api.IsRunning);
        Assert.Equal(0, api.Port);

        var port = api.Start(0);
        Assert.True(port > 0);
        Assert.True(api.IsRunning);
        Assert.True(api.LoopbackOnly);
        Assert.Equal(port, api.Port);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var health = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health", Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("\"status\":\"ok\"", await health.Content.ReadAsStringAsync(Ct).ConfigureAwait(true), StringComparison.Ordinal);

        var tools = await http.GetStringAsync($"http://127.0.0.1:{port}/api/v1/tools", Ct).ConfigureAwait(true);
        Assert.Contains("\"count\":37", tools, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"hex\"", tools, StringComparison.Ordinal);

        var version = await http.GetStringAsync($"http://127.0.0.1:{port}/api/v1/version", Ct).ConfigureAwait(true);
        Assert.Contains("\"version\":", version, StringComparison.Ordinal);

        var missing = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/nope", Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var post = await http.PostAsync($"http://127.0.0.1:{port}/api/v1/health", new StringContent("{}", Encoding.UTF8, "application/json"), Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);

        var logs = api.SnapshotLogs();
        Assert.True(logs.Count >= 5, $"expected >= 5 logs, got {logs.Count}");
        Assert.Contains(logs, static entry => entry.Path == "/api/v1/health" && entry.StatusCode == 200 && entry.Method == "GET");
        Assert.Contains(logs, static entry => entry.Path == "/api/v1/nope" && entry.StatusCode == 404);
        Assert.Equal("/api/v1/health", logs[0].Path);
        Assert.Equal(405, logs[0].StatusCode);

        api.Stop();
        Assert.False(api.IsRunning);
    }

    [Fact]
    public async Task LocalApi_TokenProtectsEndpoints_AndOnlyExposesHasToken()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        Assert.False(api.HasToken);
        var token = api.GenerateToken();
        Assert.True(api.HasToken);
        Assert.False(string.IsNullOrWhiteSpace(token));
        var second = api.GenerateToken();
        Assert.NotEqual(token, second);
        token = second;

        var unauthorized = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health", Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var bearer = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/health");
        bearer.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        var ok = await http.SendAsync(bearer, Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        using var header = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/tools");
        header.Headers.TryAddWithoutValidation("X-Api-Token", token);
        var okHeader = await http.SendAsync(header, Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, okHeader.StatusCode);

        var query = await http.GetStringAsync($"http://127.0.0.1:{port}/api/v1/health?token={token}", Ct).ConfigureAwait(true);
        Assert.Contains("\"status\":\"ok\"", query, StringComparison.Ordinal);

        api.ClearToken();
        Assert.False(api.HasToken);
        var open = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health", Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);

        // 请求日志只记路径（不含查询串与 token）。
        Assert.DoesNotContain(api.SnapshotLogs(), static entry => entry.Path.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LocalApi_RejectsInvalidPorts_AndBuildsExampleWithoutToken()
    {
        using var api = new LocalApiService();
        var low = Assert.Throws<NetLensException>(() => api.Start(80));
        Assert.Equal("api.invalid_port", low.Error.Code);
        var high = Assert.Throws<NetLensException>(() => api.Start(70000));
        Assert.Equal("api.invalid_port", high.Error.Code);

        var python = api.BuildExample("python");
        Assert.Contains("http://127.0.0.1:17321", python, StringComparison.Ordinal);
        Assert.Contains("/api/v1/health", python, StringComparison.Ordinal);
        Assert.Contains("urllib.request", python, StringComparison.Ordinal);

        var csharp = api.BuildExample("csharp");
        Assert.Contains("HttpClient", csharp, StringComparison.Ordinal);
        Assert.Contains("/api/v1/health", csharp, StringComparison.Ordinal);

        api.GenerateToken();
        Assert.DoesNotContain("Bearer " + api.GenerateToken(), api.BuildExample("python"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mcp_HandlesInitializeToolsListAndToolCall_OverLoopbackHttp()
    {
        using var mcp = new McpServerService();
        Assert.False(mcp.IsRunning);
        Assert.Equal("（服务未启动）", mcp.ConnectionUrl);

        var port = mcp.Start(0);
        Assert.True(port > 0);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", mcp.ConnectionUrl);
        Assert.Contains($"http://127.0.0.1:{port}/mcp", mcp.BuildConfigJson(), StringComparison.Ordinal);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var endpoint = $"http://127.0.0.1:{port}/mcp";

        var init = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}").ConfigureAwait(true);
        Assert.Contains("\"protocolVersion\":\"2025-03-26\"", init, StringComparison.Ordinal);
        Assert.Contains("\"serverInfo\":{\"name\":\"netlens\"", init, StringComparison.Ordinal);

        var list = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}").ConfigureAwait(true);
        Assert.Contains("\"netlens_run_tool\"", list, StringComparison.Ordinal);
        Assert.Contains("\"netlens_health\"", list, StringComparison.Ordinal);

        var health = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_health\"}}").ConfigureAwait(true);
        Assert.Contains("\"isError\":false", health, StringComparison.Ordinal);
        Assert.Contains("status", health, StringComparison.Ordinal);

        var run = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_run_tool\",\"arguments\":{\"toolId\":\"base64\",\"input\":\"aGVsbG8=\"}}}").ConfigureAwait(true);
        Assert.Contains("\"isError\":false", run, StringComparison.Ordinal);
        Assert.Contains("hello", run, StringComparison.Ordinal);

        var failed = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_run_tool\",\"arguments\":{\"toolId\":\"nope\",\"input\":\"x\"}}}").ConfigureAwait(true);
        Assert.Contains("\"isError\":true", failed, StringComparison.Ordinal);
        Assert.Contains("未知工具", failed, StringComparison.Ordinal);

        var unknown = await PostAsync(http, endpoint, "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"nope\"}").ConfigureAwait(true);
        Assert.Contains("\"code\":-32601", unknown, StringComparison.Ordinal);

        var broken = await PostAsync(http, endpoint, "not json").ConfigureAwait(true);
        Assert.Contains("\"code\":-32700", broken, StringComparison.Ordinal);

        var get = await http.GetAsync(endpoint, Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);

        mcp.Stop();
        Assert.False(mcp.IsRunning);
    }

    [Fact]
    public void Mcp_RejectsInvalidPorts_AndExportsStaticHelpAndConfig()
    {
        using var mcp = new McpServerService();
        var low = Assert.Throws<NetLensException>(() => mcp.Start(80));
        Assert.Equal("mcp.invalid_port", low.Error.Code);

        Assert.Equal(3, McpServerService.ToolCatalog.Count);
        Assert.Contains("tools/call", McpServerService.HelpText, StringComparison.Ordinal);
        var config = McpConfigExporter.Export(17322);
        Assert.Contains("\"mcpServers\"", config, StringComparison.Ordinal);
        Assert.Contains("http://127.0.0.1:17322/mcp", config, StringComparison.Ordinal);
    }

    private static async Task<string> PostAsync(HttpClient http, string endpoint, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(endpoint, content, Ct).ConfigureAwait(true);
        return await response.Content.ReadAsStringAsync(Ct).ConfigureAwait(true);
    }
}
