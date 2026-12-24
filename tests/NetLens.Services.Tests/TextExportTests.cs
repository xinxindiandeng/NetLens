namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Session;
using Xunit;

public sealed class TextExportTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] BinaryBody = [0, 1, 2];

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public TextExportTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败。
        }
    }

    [Fact]
    public async Task CurlExporter_RedactsSensitiveHeaders_EscapesQuotesAndSkipsGeneratedHeaders()
    {
        var headers = new HttpHeaders();
        headers.Set("Host", "api.example.com");
        headers.Set("Authorization", "Bearer secret");
        headers.Set("Cookie", "sid=abc");
        headers.Set("Content-Type", "application/json");
        headers.Set("X-Quote", "it's ok");
        headers.Set("Content-Length", "2");
        var exchange = MakeExchange(
            "POST",
            "/v1/items?x=1",
            headers,
            new BodyPayload(Encoding.UTF8.GetBytes("{}"), "application/json"),
            MakeResponse(201, "Created", "application/json", "{\"id\":1}"));

        var bytes = await CaptureBytesAsync(stream => CurlExporter.ExportAsync([exchange], stream, null, CancellationToken.None));
        var text = Encoding.UTF8.GetString(bytes);

        Assert.Equal((byte)'#', bytes[0]);
        Assert.StartsWith("#!/usr/bin/env bash\n# NetLens curl 导出：1 条 HTTP 事务\n", text, StringComparison.Ordinal);
        Assert.Contains("# [1] POST https://api.example.com/v1/items?x=1 → 201 Created · 10 ms", text);
        Assert.Contains("curl -X POST 'https://api.example.com/v1/items?x=1' \\\n", text);
        Assert.Contains("  -H 'Authorization: <已脱敏>' \\\n", text);
        Assert.Contains("  -H 'Cookie: <已脱敏>' \\\n", text);
        Assert.Contains("  -H 'Content-Type: application/json' \\\n", text);
        Assert.Contains("  -H 'X-Quote: it'\\''s ok' \\\n", text);
        Assert.Contains("  --data-raw '{}'", text);
        Assert.Contains("# 已脱敏的请求头：Authorization、Cookie（原值未输出，请按需替换）", text);
        Assert.DoesNotContain("Bearer secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sid=abc", text, StringComparison.Ordinal);
        Assert.DoesNotContain("-H 'Host", text, StringComparison.Ordinal);
        Assert.DoesNotContain("-H 'Content-Length", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CurlExporter_CommentsBinaryAndNoResponse_AndOptionsCanOmitHeadersAndBody()
    {
        var binary = new BodyPayload(BinaryBody, "application/octet-stream");
        var noResponse = MakeExchange("PUT", "/bin", null, binary, null, "no-response");
        var second = MakeExchange(
            "DELETE",
            "/x",
            null,
            new BodyPayload(Encoding.UTF8.GetBytes("abc"), "text/plain"),
            MakeResponse(204, "No Content"),
            elapsedMs: 2.5);

        var full = await CaptureAsync(stream => CurlExporter.ExportAsync([noResponse, second], stream, null, CancellationToken.None));
        Assert.Contains("# [1] PUT https://api.example.com/bin → 无响应（no-response）", full);
        Assert.Contains("# 请求体为二进制（3 B），已省略", full);
        Assert.Contains("curl -X PUT 'https://api.example.com/bin'", full);
        Assert.Contains("# [2] DELETE https://api.example.com/x → 204 No Content · 2.5 ms", full);
        Assert.Contains("--data-raw 'abc'", full);

        var minimal = await CaptureAsync(stream => CurlExporter.ExportAsync(
            [noResponse, second],
            stream,
            new CurlExportOptions(IncludeHeaders: false, IncludeBody: false),
            CancellationToken.None));
        Assert.DoesNotContain(" -H '", minimal, StringComparison.Ordinal);
        Assert.DoesNotContain("--data-raw", minimal, StringComparison.Ordinal);
        Assert.DoesNotContain("二进制", minimal, StringComparison.Ordinal);
        Assert.Contains("curl -X DELETE 'https://api.example.com/x'", minimal);
    }

    [Fact]
    public async Task MarkdownReportExporter_WritesOverviewTableDetailsAndEscapesMarkdown()
    {
        var headers1 = new HttpHeaders();
        headers1.Set("Host", "api.example.com");
        headers1.Set("Cookie", "sid=abc");
        headers1.Set("Authorization", "Bearer secret");
        headers1.Set("X-Note", "a|b");
        var responseHeaders = new HttpHeaders();
        responseHeaders.Set("Content-Type", "text/plain");
        responseHeaders.Set("Set-Cookie", "sid=abc; Path=/");
        var first = MakeExchange(
            "GET",
            "/a?x=1&y=hello%20world",
            headers1,
            null,
            MakeResponse(200, "OK", "text/plain", "OK", responseHeaders),
            elapsedMs: 10);
        var second = MakeExchange(
            "POST",
            "/b",
            null,
            new BodyPayload(Encoding.UTF8.GetBytes("name"), "application/x-www-form-urlencoded"),
            MakeResponse(404, "Not Found", "text/plain", "no```pe"),
            elapsedMs: 15);
        var session = new SessionInfo(5, "demo|web", CaptureMode.FileImport, CaptureSourceKind.File, Start, null, SessionState.Closed, 10, 2000);
        var generatedAt = new DateTimeOffset(2026, 6, 10, 12, 34, 56, TimeSpan.Zero);

        var text = await CaptureAsync(stream => MarkdownReportExporter.ExportAsync([first, second], stream, null, session, generatedAt, CancellationToken.None));

        Assert.StartsWith("# NetLens 流量分析报告\n", text, StringComparison.Ordinal);
        Assert.Contains("> 由 NetLens 导出 · 生成时间：2026-06-10 12:34:56 UTC · 会话 #5（demo\\|web）", text);
        Assert.Contains("| 事务总数 | 2 |", text);
        Assert.Contains("| 有响应 / 无响应 | 2 / 0 |", text);
        Assert.Contains("| 状态码分布 | 2xx: 1、4xx: 1 |", text);
        Assert.Contains("| 异常事务（Error 非空） | 0 |", text);
        Assert.Contains("| 平均耗时 | 12.5 ms |", text);
        Assert.Contains("| 最大耗时 | 15 ms |", text);
        Assert.Contains("| 请求体总量 | 4 B |", text);
        Assert.Contains("| 响应体总量 | 9 B |", text);
        Assert.Contains("| 1 | GET | https://api.example.com/a?x=1&y=hello%20world | 200 OK | 10 | 0 | 2 |", text);
        Assert.Contains("| 2 | POST | https://api.example.com/b | 404 Not Found | 15 | 4 | 7 |", text);
        Assert.Contains("### 1. GET https://api.example.com/a?x=1&y=hello%20world\n\n", text);
        Assert.Contains("- 协议：http/1.1 · 状态：200 OK · 耗时：10 ms · 请求时间：2026-06-10 09:00:00 UTC · Flow #7", text);
        Assert.Contains("```http\nGET /a?x=1&y=hello%20world HTTP/1.1\n```", text);
        Assert.Contains("| Cookie | <已脱敏> |", text);
        Assert.Contains("| Authorization | <已脱敏> |", text);
        Assert.Contains("| X-Note | a\\|b |", text);
        Assert.Contains("| Set-Cookie | <已脱敏> |", text);
        Assert.Contains("**响应体**（text/plain，2 B）：\n\n```text\nOK\n```", text);
        Assert.Contains("**请求体**（application/x-www-form-urlencoded，4 B）：\n\n```text\nname\n```", text);
        Assert.Contains("````text\nno```pe\n````", text);
        Assert.DoesNotContain("sid=abc", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkdownReportExporter_RespectsBodyLimitOptionsHeadersAndNoBodies()
    {
        var first = MakeExchange(
            "GET",
            "/a",
            null,
            null,
            MakeResponse(200, "OK", "text/plain", "OK"),
            elapsedMs: 10);

        var truncated = await CaptureAsync(stream => MarkdownReportExporter.ExportAsync(
            [first],
            stream,
            new MarkdownReportOptions(MaxBodyBytes: 1),
            null,
            null,
            CancellationToken.None));
        Assert.Contains("**响应体**（text/plain，2 B）：\n\n```text\nO\n```", truncated);
        Assert.Contains("> 正文已截断：原长 2 B，仅显示前 1 B。", truncated);
        Assert.DoesNotContain("会话 #", truncated, StringComparison.Ordinal);
        Assert.DoesNotContain("生成时间", truncated, StringComparison.Ordinal);

        var noHeaders = await CaptureAsync(stream => MarkdownReportExporter.ExportAsync(
            [first],
            stream,
            new MarkdownReportOptions(IncludeHeaders: false),
            null,
            null,
            CancellationToken.None));
        Assert.DoesNotContain("| 头 | 值 |", noHeaders, StringComparison.Ordinal);
        Assert.DoesNotContain("Host", noHeaders, StringComparison.Ordinal);

        var noBodies = await CaptureAsync(stream => MarkdownReportExporter.ExportAsync(
            [first],
            stream,
            new MarkdownReportOptions(IncludeBody: false),
            null,
            null,
            CancellationToken.None));
        Assert.Contains("**响应体**：未导出（导出时关闭了正文输出，共 2 B）。", noBodies);
        Assert.DoesNotContain("```text", noBodies, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkdownReportExporter_OmitsBinaryBodyAndReportsNoResponse()
    {
        var withBinary = MakeExchange(
            "GET",
            "/bin",
            null,
            null,
            MakeResponse(200, "OK", "application/octet-stream", null, bodyBytes: BinaryBody),
            elapsedMs: 10);
        var noResponse = MakeExchange("GET", "/only", null, null, null, "no-response", elapsedMs: null);

        var text = await CaptureAsync(stream => MarkdownReportExporter.ExportAsync([withBinary, noResponse], stream, null, null, null, CancellationToken.None));

        Assert.Contains("**响应体**：二进制（3 B，已省略）。", text);
        Assert.Contains("| 有响应 / 无响应 | 1 / 1 |", text);
        Assert.Contains("| 状态码分布 | 2xx: 1 |", text);
        Assert.Contains("| 异常事务（Error 非空） | 1 |", text);
        Assert.Contains("| 2 | GET | https://api.example.com/only | 无响应 | — | 0 | 0 |", text);
        Assert.Contains("- 协议：http/1.1 · 状态：无响应 · 请求时间：2026-06-10 09:00:00 UTC · Flow #7 · 异常：no-response", text);
        Assert.Contains("#### 响应\n\n无响应（未捕获到响应报文）。", text);
    }

    [Fact]
    public async Task ExportUseCase_CurlAndMarkdown_WriteFilesViaServiceAndReturnStructuredErrors()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, WriteHttpPcap("http.pcap"), "text-export");
        var curlPath = Path.Combine(_workspace, "out.sh");
        var markdownPath = Path.Combine(_workspace, "report.md");

        var curl = await host.ExportUseCase().ExecuteAsync(sessionId, curlPath, ExportFormat.Curl, null, CancellationToken.None);
        Assert.True(curl.IsSuccess);
        Assert.Equal(ExportFormat.Curl, curl.Value!.Format);
        Assert.Equal(new FileInfo(curlPath).Length, curl.Value.ByteCount);
        Assert.False(File.Exists(curlPath + ".tmp"));
        var curlText = await File.ReadAllTextAsync(curlPath, CancellationToken.None);
        Assert.StartsWith("#!/usr/bin/env bash\n", curlText, StringComparison.Ordinal);
        Assert.Contains("curl -X POST 'http://api.example.com/b'", curlText);
        Assert.Contains("--data-raw 'name'", curlText);

        var markdown = await host.ExportUseCase().ExecuteAsync(sessionId, markdownPath, ExportFormat.Markdown, null, CancellationToken.None);
        Assert.True(markdown.IsSuccess);
        Assert.Equal(ExportFormat.Markdown, markdown.Value!.Format);
        var markdownText = await File.ReadAllTextAsync(markdownPath, CancellationToken.None);
        Assert.Contains("# NetLens 流量分析报告", markdownText);
        Assert.Contains("会话 #", markdownText);
        Assert.Contains("（text-export）", markdownText);
        Assert.Contains("**响应体**（text/plain，2 B）：", markdownText);
        Assert.Contains("**请求体**（application/x-www-form-urlencoded，4 B）：", markdownText);

        var noBodiesPath = Path.Combine(_workspace, "no-bodies.md");
        var noBodies = await host.ExportUseCase().ExecuteAsync(
            sessionId,
            noBodiesPath,
            ExportFormat.Markdown,
            new HarExportOptions(IncludeBodies: false),
            CancellationToken.None);
        Assert.True(noBodies.IsSuccess);
        var noBodiesText = await File.ReadAllTextAsync(noBodiesPath, CancellationToken.None);
        Assert.Contains("未导出（导出时关闭了正文输出", noBodiesText);
        Assert.DoesNotContain("```text", noBodiesText, StringComparison.Ordinal);

        var missing = await host.ExportUseCase().ExecuteAsync(999, markdownPath, ExportFormat.Markdown, null, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("session.not_found", missing.Error.Code);

        var noQuery = new SessionService(host.Store, host.Capture, new PcapngWriter(host.Store));
        var curlError = await Assert.ThrowsAsync<NetLensException>(() => noQuery.ExportCurlAsync(sessionId, curlPath, null, CancellationToken.None));
        Assert.Equal("session.export.curl_unavailable", curlError.Error.Code);
        var markdownError = await Assert.ThrowsAsync<NetLensException>(() => noQuery.ExportMarkdownAsync(sessionId, markdownPath, null, CancellationToken.None));
        Assert.Equal("session.export.markdown_unavailable", markdownError.Error.Code);
    }

    private string WriteHttpPcap(string fileName)
    {
        const string request1 = "GET /a?x=1 HTTP/1.1\r\nHost: api.example.com\r\nCookie: sid=abc\r\n\r\n";
        const string response1 = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\n\r\nOK";
        const string request2 = "POST /b HTTP/1.1\r\nHost: api.example.com\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: 4\r\n\r\nname";
        const string response2 = "HTTP/1.1 404 Not Found\r\nContent-Type: text/plain\r\nContent-Length: 4\r\n\r\nnope";
        var frames = new (DateTimeOffset Timestamp, byte[] Frame)[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u, 0u, 0x18, Encoding.ASCII.GetBytes(request1))),
            (Start.AddMilliseconds(10), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u, 1000u + (uint)request1.Length, 0x18, Encoding.ASCII.GetBytes(response1))),
            (Start.AddMilliseconds(20), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u + (uint)request1.Length, 5000u + (uint)response1.Length, 0x18, Encoding.ASCII.GetBytes(request2))),
            (Start.AddMilliseconds(35), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u + (uint)response1.Length, 1000u + (uint)request1.Length + (uint)request2.Length, 0x18, Encoding.ASCII.GetBytes(response2))),
        };
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap(frames));
        return path;
    }

    private static async Task<long> ImportAsync(TestHost host, string pcapPath, string name)
    {
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }

    private static Exchange MakeExchange(
        string method,
        string pathAndQuery,
        HttpHeaders? headers,
        BodyPayload? body,
        HttpResponseData? response,
        string? error = null,
        double? elapsedMs = 10)
    {
        var queryIndex = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
        var path = queryIndex < 0 ? pathAndQuery : pathAndQuery[..queryIndex];
        var query = queryIndex < 0 ? string.Empty : pathAndQuery[queryIndex..];
        var requestHeaders = headers ?? new HttpHeaders();
        if (!requestHeaders.Contains("Host"))
        {
            requestHeaders.Set("Host", "api.example.com");
        }

        return new Exchange
        {
            Id = 1,
            FlowId = 7,
            Request = new HttpRequestData(method, "https", "api.example.com", path, query, "HTTP/1.1", requestHeaders, body ?? BodyPayload.Empty, Start),
            Response = response,
            Timing = new ExchangeTiming(Start, Total: elapsedMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null),
            Error = error,
        };
    }

    private static HttpResponseData MakeResponse(
        int status,
        string reason,
        string? contentType = null,
        string? body = null,
        HttpHeaders? headers = null,
        byte[]? bodyBytes = null)
    {
        var responseHeaders = headers ?? new HttpHeaders();
        if (contentType is not null)
        {
            responseHeaders.Set("Content-Type", contentType);
        }

        var payload = bodyBytes ?? Encoding.UTF8.GetBytes(body ?? string.Empty);
        return new HttpResponseData(
            status,
            reason,
            "HTTP/1.1",
            responseHeaders,
            payload.Length == 0 ? BodyPayload.Empty : new BodyPayload(payload, contentType),
            Start.AddMilliseconds(10),
            IsComplete: true);
    }

    private static async Task<string> CaptureAsync(Func<Stream, ValueTask> write) =>
        Encoding.UTF8.GetString(await CaptureBytesAsync(write));

    private static async Task<byte[]> CaptureBytesAsync(Func<Stream, ValueTask> write)
    {
        using var stream = new MemoryStream();
        await write(stream);
        return stream.ToArray();
    }
}
