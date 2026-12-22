namespace NetLens.Services.Tests;

using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Filtering;
using NetLens.Modules.Storage;
using NetLens.Services.Filtering;
using NetLens.Services.Search;
using Xunit;

/// <summary>
/// 搜索结果与索引测试：FTS5 持久化索引 / 内存索引两条路径、关键字（子串/整词/正则/十六进制）、
/// 协议字段精确检索、协议限定、显示过滤器预过滤、下一条起点与命中上限，以及输入校验错误。
/// </summary>
public sealed class SearchTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public SearchTests() => Directory.CreateDirectory(_workspace);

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
    public async Task SearchTraffic_WithFts5Index_SupportsKeywordsFieldsProtocolsPreFilterAndPaging()
    {
        var dbPath = Path.Combine(_workspace, "search.db");
        using var host = new TestHost(databasePath: dbPath);
        var sessionId = await ImportSampleHarAsync(host);
        using var index = new Fts5SearchIndex(dbPath);
        var useCase = CreateUseCase(host, index);
        var ct = TestContext.Current.CancellationToken;

        // 1) 关键字：FTS5 trigram 索引命中响应正文唯一词，第二次查询直接复用已覆盖索引。
        var keyword = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword"), ct);
        Assert.True(keyword.IsSuccess);
        Assert.Equal(1, keyword.Value!.Count);
        var hit = keyword.Value.Hits[0];
        Assert.Equal("Payload", hit.Location);
        Assert.Contains("uniqueword", hit.Snippet);
        Assert.Contains(hit.Spans, span => span.Length == "uniqueword".Length);
        Assert.True(index.CoversSession(sessionId));

        var second = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "gamma"), ct);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, second.Value!.Count);
        Assert.Contains("gamma response", second.Value.Hits[0].Snippet);

        // 2) 整词 / 正则 / 十六进制 / 大小写。
        var word = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "gamma", Mode: SearchMode.WholeWord), ct);
        Assert.Equal(1, word.Value!.Count);
        var regex = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "gam+ma", Mode: SearchMode.Regex), ct);
        Assert.Equal(1, regex.Value!.Count);
        var hex = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "67616d6d61", Mode: SearchMode.HexBytes), ct);
        Assert.Equal(1, hex.Value!.Count);
        Assert.Contains("gamma", hex.Value.Hits[0].Snippet);
        var upper = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "GAMMA"), ct);
        Assert.Equal(1, upper.Value!.Count);
        var strict = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "GAMMA", CaseSensitive: true), ct);
        Assert.Equal(0, strict.Value!.Count);

        // 3) 协议限定与显示过滤器预过滤。
        var httpOnly = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword", Protocol: "http"), ct);
        Assert.Equal(1, httpOnly.Value!.Count);
        var dnsOnly = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword", Protocol: "dns"), ct);
        Assert.Equal(0, dnsOnly.Value!.Count);
        // 预过滤作用在「命中所在的包」上：响应包不含 Host 请求头，因此用两端都成立的 tcp.port 断言。
        var filtered = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword", Filter: "tcp.port == 80"), ct);
        Assert.Equal(1, filtered.Value!.Count);
        var filteredOut = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword", Filter: "tcp.port == 8080"), ct);
        Assert.Equal(0, filteredOut.Value!.Count);

        // 4) 协议字段检索：字段原始值（api.example.com）与显示值（Host: api.example.com）都能命中。
        var byValue = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "api.example.com", Mode: SearchMode.ExactField, Field: "http.host"), ct);
        Assert.True(byValue.IsSuccess);
        Assert.Equal(2, byValue.Value!.Count);
        Assert.All(byValue.Value.Hits, item =>
        {
            Assert.Equal("Field", item.Location);
            Assert.Equal("http.host=api.example.com", item.Snippet);
        });
        var byDisplay = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "Host: api.example.com", Mode: SearchMode.ExactField, Field: "http.host"), ct);
        Assert.Equal(2, byDisplay.Value!.Count);
        var method = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "POST", Mode: SearchMode.ExactField, Field: "http.request.method"), ct);
        Assert.Equal(1, method.Value!.Count);
        Assert.Contains("http.request.method=POST", method.Value.Hits[0].Snippet);

        // 5) 下一条起点与命中上限截断。
        var next = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "api.example.com", Mode: SearchMode.ExactField, Field: "http.host", AfterPacketId: byValue.Value.Hits[0].PacketId), ct);
        Assert.Equal(1, next.Value!.Count);
        Assert.Equal(byValue.Value.Hits[1].PacketId, next.Value.Hits[0].PacketId);
        var last = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "api.example.com", Mode: SearchMode.ExactField, Field: "http.host", AfterPacketId: byValue.Value.Hits[^1].PacketId), ct);
        Assert.Equal(0, last.Value!.Count);

        var limited = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "api.example.com", Mode: SearchMode.ExactField, Field: "http.host", MaxResults: 1), ct);
        Assert.Equal(1, limited.Value!.Count);
        Assert.True(limited.Value.Truncated);
    }

    [Fact]
    public async Task SearchTraffic_WithInMemoryIndex_CoversAllScopesAndValidatesInput()
    {
        using var host = new TestHost();
        var sessionId = await ImportSampleHarAsync(host);
        var index = new InMemorySearchIndex();
        var useCase = CreateUseCase(host, index);
        var ct = TestContext.Current.CancellationToken;

        var payload = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword"), ct);
        Assert.True(payload.IsSuccess);
        Assert.Equal(1, payload.Value!.Count);
        Assert.True(index.CoversSession(sessionId));

        // Scope=PacketBytes 走整包字节扫描（索引只覆盖负载文本），能找到以太网/IP/TCP 头中的字节序列。
        var packetBytes = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "HTTP/1.1", Scope: SearchScope.PacketBytes), ct);
        Assert.True(packetBytes.Value!.Count >= 2);
        Assert.All(packetBytes.Value.Hits, item => Assert.Equal("PacketBytes", item.Location));

        var all = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "uniqueword", Scope: SearchScope.All), ct);
        Assert.Equal(1, all.Value!.Count);

        var badSession = await useCase.ExecuteAsync(new SearchTrafficCommand(0, "x"), ct);
        Assert.False(badSession.IsSuccess);
        Assert.Equal(ErrorKind.Validation, badSession.Error!.Kind);
        Assert.Equal("app.search.invalid_session", badSession.Error.Code);

        var badLimit = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "x", MaxResults: 0), ct);
        Assert.False(badLimit.IsSuccess);
        Assert.Equal("app.search.invalid_limit", badLimit.Error!.Code);

        var badFilter = await useCase.ExecuteAsync(new SearchTrafficCommand(sessionId, "x", Filter: "((("), ct);
        Assert.False(badFilter.IsSuccess);
        Assert.Equal(ErrorKind.Validation, badFilter.Error!.Kind);
    }

    private static SearchTrafficUseCase CreateUseCase(TestHost host, ISearchIndex index) =>
        new(new FilterSearchService(host.Store, host.Pipeline, index), host.Runner);

    private async Task<long> ImportSampleHarAsync(TestHost host)
    {
        var harPath = Path.Combine(_workspace, "search.har");
        await File.WriteAllTextAsync(harPath, SampleHar, TestContext.Current.CancellationToken);
        var imported = await host.ImportUseCase().ExecuteAsync(harPath, "search", TestContext.Current.CancellationToken);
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
