namespace NetLens.Services.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Session;
using Xunit;

/// <summary>
/// HAR 导入与 JSON/CSV 导出测试：HAR 解析与回放编码、导入后走通事务/查询链路、导出 HAR 再导入的往返一致性、
/// 非法/空 HAR 的结构化错误，以及 IExporter 家族（JsonExporter / CsvExporter）的字段、顺序、转义与归属列。
/// </summary>
public sealed class HarImportAndExportTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public HarImportAndExportTests() => Directory.CreateDirectory(_workspace);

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
    public async Task ImportHar_ReplaysEntriesAsPacketsExchangesAndQueryableTraffic()
    {
        using var host = new TestHost();
        var harPath = WriteHar("sample.har", BuildSampleHar());

        var imported = await host.ImportUseCase().ExecuteAsync(harPath, "from-har", CancellationToken.None);

        Assert.True(imported.IsSuccess);
        var info = imported.Value!;
        Assert.True(info.SessionId > 0);
        Assert.Equal(CaptureMode.FileImport, info.Mode);
        Assert.Equal(CaptureSourceKind.File, info.SourceKind);
        // 每条事务：3 次握手 + 请求分段（3000 字节请求体拆 3 段）+ 响应分段 + 3 次挥手。
        Assert.Equal(8 + 8 + 10, info.PacketCount);
        Assert.True(info.ByteCount > 0);

        // 1) 事务链路：按流首包时间排序，字段与正文完整可读。
        var exchanges = await ReadExchangesAsync(host, info.SessionId);
        Assert.Equal(3, exchanges.Count);

        var first = exchanges[0];
        Assert.Equal("GET", first.Request.Method);
        Assert.Equal("http", first.Request.Scheme);
        Assert.Equal("api.example.com", first.Request.Host);
        Assert.Equal("/a", first.Request.Path);
        Assert.Equal("x=1&y=hello%20world", first.Request.QueryString);
        Assert.Equal("sid=abc", first.Request.Headers.Get("Cookie"));
        Assert.Equal("v1", first.Request.Headers.Get("X-Custom"));
        Assert.Equal(200, first.Response!.StatusCode);
        Assert.Equal("OK", first.Response.ReasonPhrase);
        Assert.Equal("text/plain", first.Response.Headers.Get("Content-Type"));
        Assert.Equal("a=b; Path=/", first.Response.Headers.Get("Set-Cookie"));
        Assert.Equal("OK", first.Response.Body.AsText());
        // 握手后第 2ms 发出请求首字节（回放编码约定），事务起始时间取请求首字节的抓包时间戳。
        Assert.Equal(Start.AddMilliseconds(2), first.Timing.StartedAt);
        Assert.Equal(ExchangeOrigin.RawReassembled, first.Origin);

        var second = exchanges[1];
        Assert.Equal("POST", second.Request.Method);
        Assert.Equal("/b", second.Request.Path);
        Assert.Equal("name", second.Request.Body.AsText());
        Assert.Equal(404, second.Response!.StatusCode);
        Assert.Equal("nope", second.Response.Body.AsText());
        Assert.Equal(Start.AddSeconds(5).AddMilliseconds(2), second.Timing.StartedAt);

        var third = exchanges[2];
        Assert.Equal("POST", third.Request.Method);
        Assert.Equal(3000, third.Request.Body.RawLength);
        Assert.Equal(new string('a', 3000), third.Request.Body.AsText());
        Assert.Equal(200, third.Response!.StatusCode);
        Assert.Equal(new byte[] { 0, 1, 2 }, third.Response.Body.Raw.ToArray());

        // 2) 查询链路：流表、包分页都基于导入的帧正常产出。
        var flows = await host.ListFlowsUseCase().ExecuteAsync(info.SessionId, CancellationToken.None);
        Assert.True(flows.IsSuccess);
        Assert.Equal(3, flows.Value!.Count);

        var page = await host.QueryUseCase().ExecuteAsync(info.SessionId, null, 50, CancellationToken.None);
        Assert.True(page.IsSuccess);
        Assert.Equal(26, page.Value!.Items.Count);
        Assert.Equal(new long[] { 1, 2, 3 }, page.Value.Items.Take(3).Select(row => row.Sequence));
    }

    [Fact]
    public async Task ImportHar_RoundTripsExportedHarThroughExistingQueryChain()
    {
        using var host = new TestHost();
        var pcapPath = WriteHttpPcap("roundtrip.pcap");
        var originalImport = await host.ImportUseCase().ExecuteAsync(pcapPath, "original", CancellationToken.None);
        Assert.True(originalImport.IsSuccess);
        var originalId = originalImport.Value!.SessionId;
        var harPath = Path.Combine(_workspace, "exported.har");

        var exported = await host.ExportUseCase().ExecuteAsync(originalId, harPath, ExportFormat.Har, null, CancellationToken.None);
        Assert.True(exported.IsSuccess);
        var reimported = await host.ImportUseCase().ExecuteAsync(harPath, "replayed", CancellationToken.None);
        Assert.True(reimported.IsSuccess);

        var original = await ReadExchangesAsync(host, originalId);
        var replayed = await ReadExchangesAsync(host, reimported.Value!.SessionId);
        Assert.Equal(original.Count, replayed.Count);
        Assert.Equal(2, replayed.Count);
        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(original[i].Request.Method, replayed[i].Request.Method);
            Assert.Equal(original[i].Request.Url.ToString(), replayed[i].Request.Url.ToString());
            Assert.Equal(original[i].Response!.StatusCode, replayed[i].Response!.StatusCode);
            Assert.Equal(original[i].Response!.ReasonPhrase, replayed[i].Response!.ReasonPhrase);
            Assert.Equal(original[i].Request.Body.AsText(), replayed[i].Request.Body.AsText());
            Assert.Equal(original[i].Response!.Body.AsText(), replayed[i].Response!.Body.AsText());
            Assert.Equal(original[i].Request.Headers.Get("Cookie"), replayed[i].Request.Headers.Get("Cookie"));
            Assert.Equal(original[i].Response!.Headers.Get("Set-Cookie"), replayed[i].Response!.Headers.Get("Set-Cookie"));
        }
    }

    [Fact]
    public async Task ImportHar_RejectsInvalidEmptyAndAllSkippedFiles()
    {
        using var host = new TestHost();
        var useCase = host.ImportUseCase();

        var invalid = await useCase.ExecuteAsync(WriteHar("bad.har", "{ not json"), null, CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("session.import.invalid_har", invalid.Error.Code);

        var noEntries = await useCase.ExecuteAsync(WriteHar("no-entries.har", "{\"log\":{\"version\":\"1.2\"}}"), null, CancellationToken.None);
        Assert.False(noEntries.IsSuccess);
        Assert.Equal("session.import.invalid_har", noEntries.Error!.Code);

        var empty = await useCase.ExecuteAsync(WriteHar("empty.har", "{\"log\":{\"version\":\"1.2\",\"entries\":[]}}"), null, CancellationToken.None);
        Assert.False(empty.IsSuccess);
        Assert.Equal(ErrorKind.Validation, empty.Error!.Kind);
        Assert.Equal("session.import.empty_har", empty.Error.Code);

        const string skipped = "{\"log\":{\"entries\":[{\"startedDateTime\":\"2026-06-10T09:00:00Z\",\"request\":{\"method\":\"GET\",\"url\":\"ftp://example.com/a\"}}]}}";
        var allSkipped = await useCase.ExecuteAsync(WriteHar("skipped.har", skipped), null, CancellationToken.None);
        Assert.False(allSkipped.IsSuccess);
        Assert.Equal("session.import.empty_har", allSkipped.Error!.Code);
        Assert.Contains("共跳过 1 条", allSkipped.Error.Message);

        var missing = await useCase.ExecuteAsync(Path.Combine(_workspace, "missing.har"), null, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
    }

    [Fact]
    public async Task ExportJsonAndCsv_WritePacketsInSequenceOrderWithStableFields()
    {
        using var host = new TestHost();
        var imported = await host.ImportUseCase().ExecuteAsync(WriteHttpPcap("json-csv.pcap"), "structured", CancellationToken.None);
        Assert.True(imported.IsSuccess);
        var sessionId = imported.Value!.SessionId;
        var jsonPath = Path.Combine(_workspace, "packets.json");
        var csvPath = Path.Combine(_workspace, "packets.csv");

        var jsonResult = await host.ExportUseCase().ExecuteAsync(sessionId, jsonPath, ExportFormat.Json, null, CancellationToken.None);
        var csvResult = await host.ExportUseCase().ExecuteAsync(sessionId, csvPath, ExportFormat.Csv, null, CancellationToken.None);
        Assert.True(jsonResult.IsSuccess);
        Assert.True(csvResult.IsSuccess);
        Assert.Equal(ExportFormat.Json, jsonResult.Value!.Format);
        Assert.Equal(ExportFormat.Csv, csvResult.Value!.Format);
        Assert.Equal(new FileInfo(jsonPath).Length, jsonResult.Value.ByteCount);
        Assert.Equal(new FileInfo(csvPath).Length, csvResult.Value.ByteCount);

        using (var document = JsonDocument.Parse(await File.ReadAllBytesAsync(jsonPath, TestContext.Current.CancellationToken)))
        {
            var root = document.RootElement;
            Assert.Equal(JsonExporter.FormatId, root.GetProperty("format").GetString());
            Assert.Equal(sessionId, root.GetProperty("sessionId").GetInt64());
            Assert.Equal(4, root.GetProperty("packetCount").GetInt32());
            var packets = root.GetProperty("packets");
            Assert.Equal(4, packets.GetArrayLength());
            Assert.Equal(new long[] { 1, 2, 3, 4 }, packets.EnumerateArray().Select(packet => packet.GetProperty("sequence").GetInt64()));

            var request = packets[0];
            Assert.Equal("10.0.0.1:12345", request.GetProperty("src").GetString());
            Assert.Equal("10.0.0.2:80", request.GetProperty("dst").GetString());
            Assert.Equal("ethernet", request.GetProperty("topProtocol").GetString());
            Assert.Equal("http", request.GetProperty("application").GetString());
            // 离线 pcap 无方向元数据，方向为 unknown（HAR 回放帧则按客户端/服务端方向标记）。
            Assert.Equal("unknown", request.GetProperty("direction").GetString());
            Assert.Equal("pass", request.GetProperty("verdict").GetString());
            Assert.True(request.GetProperty("length").GetInt32() > 40);
            Assert.Equal(request.GetProperty("length").GetInt32(), request.GetProperty("originalLength").GetInt32());
            Assert.Equal(1, request.GetProperty("flowId").GetInt64());
            Assert.Equal(JsonValueKind.Null, request.GetProperty("appId").ValueKind);
            Assert.Equal(JsonValueKind.Null, request.GetProperty("pid").ValueKind);
            Assert.Equal(JsonValueKind.Null, request.GetProperty("logicalAppId").ValueKind);

            var response = packets[1];
            Assert.Equal("10.0.0.2:80", response.GetProperty("src").GetString());
            Assert.Equal("10.0.0.1:12345", response.GetProperty("dst").GetString());
            Assert.Equal("unknown", response.GetProperty("direction").GetString());
        }

        var csvText = await File.ReadAllTextAsync(csvPath, TestContext.Current.CancellationToken);
        Assert.Contains("\r\n", csvText, StringComparison.Ordinal);
        var lines = csvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Equal(string.Join(',', CsvExporter.DefaultColumns), lines[0]);
        var header = lines[0].Split(',');
        var firstRow = lines[1].Split(',');
        Assert.Equal(header.Length, firstRow.Length);
        Assert.Equal("1", firstRow[Array.IndexOf(header, "sequence")]);
        Assert.Equal("10.0.0.1:12345", firstRow[Array.IndexOf(header, "src")]);
        Assert.Equal("10.0.0.2:80", firstRow[Array.IndexOf(header, "dst")]);
        Assert.Equal("tcp", firstRow[Array.IndexOf(header, "transport")]);
        Assert.Equal("http", firstRow[Array.IndexOf(header, "application")]);
        Assert.Equal(string.Empty, firstRow[Array.IndexOf(header, "app_id")]);
        Assert.Equal("4", lines[4].Split(',')[Array.IndexOf(header, "sequence")]);

        // PacketIds 过滤：只导出指定包（仍按 Sequence 顺序）。
        var allPackets = new List<PacketRecord>();
        await foreach (var packet in host.Store.QueryPacketsAsync(new PacketQuery(sessionId), TestContext.Current.CancellationToken))
        {
            allPackets.Add(packet);
        }

        using var filtered = new MemoryStream();
        await new JsonExporter(host.Store).ExportAsync(
            new ExportRequest(sessionId, ExportFormat.Json, PacketIds: [allPackets[3].Id, allPackets[0].Id]),
            filtered,
            TestContext.Current.CancellationToken);
        using var filteredDoc = JsonDocument.Parse(filtered.ToArray());
        Assert.Equal(2, filteredDoc.RootElement.GetProperty("packetCount").GetInt32());
        Assert.Equal(new long[] { 1, 4 }, filteredDoc.RootElement.GetProperty("packets").EnumerateArray().Select(packet => packet.GetProperty("sequence").GetInt64()));

        // 自定义列与非法列名校验。
        using var custom = new MemoryStream();
        await new CsvExporter(host.Store, new CsvExporterOptions(["sequence", "src"])).ExportAsync(
            new ExportRequest(sessionId, ExportFormat.Csv),
            custom,
            TestContext.Current.CancellationToken);
        var customLines = Encoding.UTF8.GetString(custom.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("sequence,src", customLines[0]);
        Assert.Equal("1,10.0.0.1:12345", customLines[1]);
        Assert.Throws<ArgumentException>(() => new CsvExporter(host.Store, new CsvExporterOptions(["sequence", "nope"])));
    }

    [Fact]
    public async Task ExportJsonAndCsv_IncludeAttributionColumnsWhenPresentAndEscapeCsv()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var sessionId = await host.Store.CreateSessionAsync("attribution", CaptureMode.FileImport, CaptureSourceKind.File, null, ct);
        var flowKey = new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 50000, IPAddress.Parse("10.0.0.2"), 80);
        var owned = new PacketRecord
        {
            SessionId = sessionId,
            Sequence = 1,
            FlowKey = flowKey,
            Timestamp = Start,
            CapturedLength = 60,
            OriginalLength = 60,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Http1,
            Ownership = new PacketOwnership("win:path:abc", "odd,\"name\".exe", 4242, @"C:\Tools\odd.exe", AppAttributionSource.WindowsTcpTable, AttributionConfidence.High),
        };
        var plain = new PacketRecord
        {
            SessionId = sessionId,
            Sequence = 2,
            FlowKey = flowKey,
            Timestamp = Start.AddMilliseconds(1),
            CapturedLength = 60,
            OriginalLength = 60,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Unknown,
        };
        await host.Store.AppendPacketsAsync(sessionId, [owned, plain], ct);

        using var csv = new MemoryStream();
        await new CsvExporter(host.Store).ExportAsync(new ExportRequest(sessionId, ExportFormat.Csv), csv, ct);
        var lines = Encoding.UTF8.GetString(csv.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        var header = SplitCsvLine(lines[0]);
        var ownedFields = SplitCsvLine(lines[1]);
        Assert.Equal("csv", new CsvExporter(host.Store).Id);
        Assert.Equal(".csv", new CsvExporter(host.Store).FileExtension);
        Assert.Equal("win:path:abc", ownedFields[Array.IndexOf(header, "app_id")]);
        // 逗号与引号按 RFC 4180 转义：整体加引号且内部引号翻倍。
        Assert.Contains("\"odd,\"\"name\"\".exe\"", lines[1]);
        Assert.Equal("4242", ownedFields[Array.IndexOf(header, "pid")]);
        Assert.Equal(@"C:\Tools\odd.exe", ownedFields[Array.IndexOf(header, "instance")]);
        Assert.Equal("WindowsTcpTable", ownedFields[Array.IndexOf(header, "source")]);
        Assert.Equal("High", ownedFields[Array.IndexOf(header, "confidence")]);
        Assert.Equal("attributed", ownedFields[Array.IndexOf(header, "state")]);
        Assert.Equal(string.Empty, ownedFields[Array.IndexOf(header, "logical_app_id")]);

        var plainLine = lines[2];
        Assert.StartsWith("2,", plainLine, StringComparison.Ordinal);
        Assert.EndsWith(",,,,,", plainLine, StringComparison.Ordinal);

        using var json = new MemoryStream();
        await new JsonExporter(host.Store).ExportAsync(new ExportRequest(sessionId, ExportFormat.Json), json, ct);
        using var document = JsonDocument.Parse(json.ToArray());
        var packets = document.RootElement.GetProperty("packets");
        var ownedJson = packets[0];
        Assert.Equal("win:path:abc", ownedJson.GetProperty("appId").GetString());
        Assert.Equal("odd,\"name\".exe", ownedJson.GetProperty("appName").GetString());
        Assert.Equal(4242, ownedJson.GetProperty("pid").GetInt32());
        Assert.Equal(@"C:\Tools\odd.exe", ownedJson.GetProperty("instance").GetString());
        Assert.Equal("High", ownedJson.GetProperty("confidence").GetString());
        Assert.Equal("attributed", ownedJson.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, ownedJson.GetProperty("logicalAppId").ValueKind);
        Assert.Equal(JsonValueKind.Null, packets[1].GetProperty("appId").ValueKind);
        Assert.Equal("json", new JsonExporter(host.Store).Id);
        Assert.Equal(".json", new JsonExporter(host.Store).FileExtension);
    }

    /// <summary>最小 RFC 4180 行解析（支持引号包裹与引号翻转义），仅测试断言用。</summary>
    private static string[] SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var builder = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];
            if (quoted)
            {
                if (character == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    builder.Append('"');
                    i++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    builder.Append(character);
                }
            }
            else if (character == '"')
            {
                quoted = true;
            }
            else if (character == ',')
            {
                fields.Add(builder.ToString());
                builder.Clear();
            }
            else
            {
                builder.Append(character);
            }
        }

        fields.Add(builder.ToString());
        return [.. fields];
    }

    private static async Task<List<Exchange>> ReadExchangesAsync(TestHost host, long sessionId)
    {
        var exchanges = new List<Exchange>();
        await foreach (var exchange in host.Query.QueryExchangesAsync(new ExchangeQuery(sessionId, MaxLimit: 100), TestContext.Current.CancellationToken))
        {
            exchanges.Add(exchange);
        }

        return exchanges;
    }

    private string WriteHar(string fileName, string content)
    {
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private string WriteHttpPcap(string fileName)
    {
        const string request1 = "GET /a?x=1&y=hello%20world HTTP/1.1\r\nHost: api.example.com\r\nCookie: sid=abc; theme=dark\r\n\r\n";
        const string response1 = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nSet-Cookie: a=b; Path=/\r\n\r\nOK";
        const string request2 = "POST /b HTTP/1.1\r\nHost: api.example.com\r\nContent-Length: 4\r\n\r\nname";
        const string response2 = "HTTP/1.1 404 Not Found\r\nContent-Type: text/plain\r\nContent-Length: 4\r\n\r\nnope";
        var frames = new (DateTimeOffset Timestamp, byte[] Frame)[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u, 0u, 0x18, Encoding.ASCII.GetBytes(request1))),
            (Start.AddMilliseconds(10), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u, 1025u, 0x18, Encoding.ASCII.GetBytes(response1))),
            (Start.AddMilliseconds(20), PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000u + (uint)request1.Length, 5000u + (uint)response1.Length, 0x18, Encoding.ASCII.GetBytes(request2))),
            (Start.AddMilliseconds(35), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000u + (uint)response1.Length, 1000u + (uint)request1.Length + (uint)request2.Length, 0x18, Encoding.ASCII.GetBytes(response2))),
        };
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap(frames));
        return path;
    }

    private static string BuildSampleHar()
    {
        var bigBody = new string('a', 3000);
        return $$"""
        {
          "log": {
            "version": "1.2",
            "creator": { "name": "test", "version": "1.0" },
            "entries": [
              {
                "startedDateTime": "2026-06-10T09:00:00.0000000+00:00",
                "time": 12,
                "request": {
                  "method": "GET",
                  "url": "http://api.example.com/a?x=1&y=hello%20world",
                  "httpVersion": "HTTP/1.1",
                  "cookies": [],
                  "headers": [
                    { "name": "Host", "value": "api.example.com" },
                    { "name": "Cookie", "value": "sid=abc" },
                    { "name": "X-Custom", "value": "v1" },
                    { "name": ":authority", "value": "ignored.example" }
                  ],
                  "queryString": [
                    { "name": "x", "value": "1" },
                    { "name": "y", "value": "hello world" }
                  ],
                  "headersSize": -1,
                  "bodySize": 0
                },
                "response": {
                  "status": 200,
                  "statusText": "OK",
                  "httpVersion": "HTTP/1.1",
                  "cookies": [],
                  "headers": [
                    { "name": "Content-Type", "value": "text/plain" },
                    { "name": "Content-Length", "value": "2" },
                    { "name": "Set-Cookie", "value": "a=b; Path=/" }
                  ],
                  "content": { "size": 2, "mimeType": "text/plain", "text": "OK" },
                  "redirectURL": "",
                  "headersSize": -1,
                  "bodySize": 2
                },
                "cache": {},
                "timings": { "send": 0, "wait": 10, "receive": 2 },
                "serverIPAddress": "10.0.0.2",
                "connection": "80"
              },
              {
                "startedDateTime": "2026-06-10T09:00:05.0000000+00:00",
                "time": 5,
                "request": {
                  "method": "post",
                  "url": "http://api.example.com/b",
                  "httpVersion": "HTTP/1.1",
                  "headers": [
                    { "name": "Host", "value": "api.example.com" },
                    { "name": "Content-Type", "value": "application/x-www-form-urlencoded" },
                    { "name": "Content-Length", "value": "4" }
                  ],
                  "postData": { "mimeType": "application/x-www-form-urlencoded", "text": "name" }
                },
                "response": {
                  "status": 404,
                  "statusText": "Not Found",
                  "httpVersion": "HTTP/1.1",
                  "headers": [{ "name": "Content-Type", "value": "text/plain" }],
                  "content": { "size": 4, "mimeType": "text/plain", "text": "nope" }
                },
                "timings": { "wait": 3 },
                "serverIPAddress": "10.0.0.2"
              },
              {
                "startedDateTime": "2026-06-10T09:00:09.0000000+00:00",
                "request": {
                  "method": "POST",
                  "url": "http://api.example.com/big",
                  "httpVersion": "HTTP/1.1",
                  "headers": [{ "name": "Host", "value": "api.example.com" }],
                  "postData": { "mimeType": "text/plain", "text": "{{bigBody}}" }
                },
                "response": {
                  "status": 200,
                  "statusText": "OK",
                  "httpVersion": "HTTP/1.1",
                  "headers": [{ "name": "Content-Type", "value": "application/octet-stream" }],
                  "content": { "size": 3, "mimeType": "application/octet-stream", "text": "AAEC", "encoding": "base64" }
                },
                "timings": { "wait": 1 }
              }
            ]
          }
        }
        """;
    }
}
