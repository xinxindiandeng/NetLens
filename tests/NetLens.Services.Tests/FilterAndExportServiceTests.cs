namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Exporting;
using NetLens.Services.Filtering;
using Xunit;

/// <summary>
/// P1 收口服务测试：<see cref="FilterSearchService"/>（编译+搜索统一入口，未配存储时仅编译可用）
/// 与 <see cref="ExportService"/>（导出器清单、请求校验、文件落盘与用例回传）。
/// </summary>
public sealed class FilterAndExportServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public FilterAndExportServiceTests() => Directory.CreateDirectory(_workspace);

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
    public void Compile_ValidAndInvalid_ReturnsStructuredResult()
    {
        var service = new FilterSearchService();
        var ok = service.Compile("tcp.port == 80");
        Assert.True(ok.IsSuccess);
        Assert.NotNull(ok.Value);

        var bad = service.Compile("tcp.port ==");
        Assert.False(bad.IsSuccess);
        Assert.Equal(ErrorKind.Validation, bad.Error!.Kind);
        Assert.False(string.IsNullOrWhiteSpace(bad.Error.Code));
    }

    [Fact]
    public async Task SearchWithoutStore_OnlyCompileAvailable()
    {
        var service = new FilterSearchService();
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CountAsync(new SearchRequest { SessionId = 1, Text = "x" }, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.FindNextAsync(new SearchRequest { SessionId = 1, Text = "x" }, 0, ct));
    }

    [Fact]
    public async Task SearchWithStore_FindsPayloadHit_AndFindNextAdvances()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var sessionId = await ImportSampleAsync(host, ct);
        var service = new FilterSearchService(host.Store, host.Pipeline);

        var hits = new List<SearchHit>();
        await foreach (var hit in service.SearchAsync(
            new SearchRequest { SessionId = sessionId, Text = "uniqueword", MaxResults = 10 },
            null,
            ct))
        {
            hits.Add(hit);
        }

        var single = Assert.Single(hits);
        Assert.Contains("uniqueword", single.Snippet, StringComparison.Ordinal);
        Assert.Equal(1, await service.CountAsync(new SearchRequest { SessionId = sessionId, Text = "gamma", MaxResults = 10 }, ct));
        var next = await service.FindNextAsync(
            new SearchRequest { SessionId = sessionId, Text = "uniqueword", MaxResults = 10 },
            single.PacketId,
            ct);
        Assert.Null(next);
    }

    [Fact]
    public void Exporters_ListAllFormats()
    {
        using var host = new TestHost();
        var service = new ExportService(host.Sessions);
        var list = service.ListExporters();

        Assert.Equal(6, list.Count);
        Assert.Equal(
            [ExportFormat.PcapNg, ExportFormat.Har, ExportFormat.Json, ExportFormat.Csv, ExportFormat.Curl, ExportFormat.Markdown],
            list.Select(static item => item.Format).ToArray());
        Assert.All(list, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Id));
            Assert.StartsWith(".", item.Extension, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(item.DisplayName));
        });
    }

    [Fact]
    public async Task Export_ValidatesRequest_ReturnsStructuredErrors()
    {
        using var host = new TestHost();
        var service = new ExportService(host.Sessions);
        var ct = TestContext.Current.CancellationToken;

        var badSession = await service.ExportAsync(
            new SessionExportRequest(ExportFormat.Json, 0, Path.Combine(_workspace, "a.json")),
            null,
            ct);
        Assert.False(badSession.IsSuccess);
        Assert.Equal(ErrorKind.Validation, badSession.Error!.Kind);
        Assert.Equal("app.export.invalid_session", badSession.Error.Code);

        var emptyPath = await service.ExportAsync(
            new SessionExportRequest(ExportFormat.Json, 1, " "),
            null,
            ct);
        Assert.False(emptyPath.IsSuccess);
        Assert.Equal("app.export.empty_path", emptyPath.Error!.Code);

        var unsupported = await service.ExportAsync(
            new SessionExportRequest((ExportFormat)999, 1, Path.Combine(_workspace, "a.bin")),
            null,
            ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("app.export.unsupported_format", unsupported.Error.Code);
    }

    [Fact]
    public async Task ExportJson_WritesFile_ReportsProgress_AndUseCaseMapsOutcome()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var sessionId = await ImportSampleAsync(host, ct);
        var output = Path.Combine(_workspace, "out.json");
        var progress = new List<int>();

        var result = await host.Export.ExportAsync(
            new SessionExportRequest(ExportFormat.Json, sessionId, output),
            new SynchronousProgress(progress),
            ct);

        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(output));
        Assert.Equal([0, 100], progress);
        Assert.Equal(sessionId, result.Value!.SessionId);
        Assert.Equal(ExportFormat.Json, result.Value.Format);
        Assert.Equal(Path.GetFullPath(output), result.Value.OutputPath);
        Assert.True(result.Value.Bytes > 0);
        Assert.InRange(result.Value.Elapsed, TimeSpan.Zero, TimeSpan.FromMinutes(1));

        var dto = await host.ExportUseCase().ExecuteAsync(
            sessionId,
            Path.Combine(_workspace, "out2.json"),
            ExportFormat.Json,
            null,
            ct);
        Assert.True(dto.IsSuccess);
        Assert.True(dto.Value!.ByteCount > 0);
        Assert.Equal(Path.GetFullPath(Path.Combine(_workspace, "out2.json")), dto.Value.OutputPath);
    }

    private sealed class SynchronousProgress(List<int> values) : IProgress<int>
    {
        public void Report(int value) => values.Add(value);
    }

    private async Task<long> ImportSampleAsync(TestHost host, CancellationToken ct)
    {
        var harPath = Path.Combine(_workspace, "sample.har");
        await File.WriteAllTextAsync(harPath, SampleHar, ct);
        var imported = await host.ImportUseCase().ExecuteAsync(harPath, "filter-export", ct);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }

    private const string SampleHar = """
        {"log":{"version":"1.2","creator":{"name":"test","version":"1"},"entries":[
        {"startedDateTime":"2026-06-10T09:00:00Z","time":10,"request":{"method":"GET","url":"http://api.example.com/a","httpVersion":"HTTP/1.1","headers":[{"name":"Host","value":"api.example.com"}]},"response":{"status":200,"statusText":"OK","httpVersion":"HTTP/1.1","headers":[{"name":"Content-Type","value":"text/plain"}],"content":{"size":23,"mimeType":"text/plain","text":"alpha uniqueword payload"}},"timings":{"wait":2}},
        {"startedDateTime":"2026-06-10T09:00:02Z","time":5,"request":{"method":"POST","url":"http://api.example.com/b","httpVersion":"HTTP/1.1","headers":[{"name":"Host","value":"api.example.com"},{"name":"Content-Type","value":"text/plain"}],"postData":{"mimeType":"text/plain","text":"beta request body"}},"response":{"status":201,"statusText":"Created","httpVersion":"HTTP/1.1","headers":[{"name":"Content-Type","value":"text/plain"}],"content":{"size":14,"mimeType":"text/plain","text":"gamma response"}},"timings":{"wait":2}}
        ]}}
        """;
}
