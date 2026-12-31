namespace NetLens.FullChain.Tests;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Models;
using NetLens.Modules.Storage.Sqlite;
using Xunit;

/// <summary>
/// 全链路用例：经真实 CLI 组合根 + SQLite 文件库驱动「导入 → 查询/过滤/搜索 → 详情/流/关注流/事务 → 多格式导出 → 回导」，
/// 覆盖成功主链路之外的异常、边界、安全与并发客户端场景。
/// </summary>
public sealed class FullChainPipelineTests
{
    [Fact]
    public async Task MainChain_ImportQuerySearchDetailFlowsFollowExchangesExportsReimport_WorksEndToEnd()
    {
        using var cli = new CliSession();
        var ct = TestContext.Current.CancellationToken;
        var pcap = cli.Workspace.WriteFile("chain.pcap", FullChainData.BuildChainPcap());

        // 1) 导入
        var import = await cli.RunAsync("import", pcap, "--name", "chain");
        Assert.Equal(0, import.Exit);
        Assert.Contains("Import finished: session 1 (chain)", import.Out);
        Assert.Contains("Packets: 3", import.Out);

        // 2) 列表 / 会话查询
        var list = await cli.RunAsync("list");
        Assert.Equal(0, list.Exit);
        Assert.Contains("1 session(s).", list.Out);
        Assert.Contains("chain", list.Out);

        var show = await cli.RunAsync("show", "1", "--limit", "10");
        Assert.Equal(0, show.Exit);
        Assert.Contains("3 row(s) on this page.", show.Out);
        Assert.Contains("Http1", show.Out);
        Assert.Contains("Dns", show.Out);

        // 3) 显示过滤：只留 HTTP 两行（请求 + 响应），不含 DNS
        var filtered = await cli.RunAsync("show", "1", "--filter", "http");
        Assert.Equal(0, filtered.Exit);
        Assert.Contains("2 row(s) on this page.", filtered.Out);
        Assert.Contains("Http1", filtered.Out);
        Assert.DoesNotContain("Dns", filtered.Out);

        // 4) 全文搜索命中最长响应载荷
        var search = await cli.RunAsync("search", "1", "hello fullchain");
        Assert.Equal(0, search.Exit);
        Assert.Contains("hello fullchain", search.Out, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0 hit(s)", search.Out);

        // 5) 单包详情（协议树字段）
        var packet = await cli.RunAsync("packet", "1");
        Assert.Equal(0, packet.Exit);
        Assert.Contains("Packet 1 (session 1, seq 1)", packet.Out);
        Assert.Contains("Top protocol:", packet.Out);
        Assert.Contains("GET", packet.Out);
        Assert.Contains("/index.html", packet.Out);

        // 6) 流 / 关注流 / HTTP 事务
        var flows = await cli.RunAsync("flows", "1");
        Assert.Equal(0, flows.Exit);
        Assert.Contains("2 flow(s).", flows.Out);

        var forward = await cli.RunAsync("follow", "1", "1", "--dir", "forward", "--max", "4096");
        Assert.Equal(0, forward.Exit);
        Assert.Contains("GET /index.html HTTP/1.1", forward.Out);
        Assert.Contains("Host: example.com", forward.Out);

        var reverse = await cli.RunAsync("follow", "1", "1", "--dir", "reverse", "--max", "4096");
        Assert.Equal(0, reverse.Exit);
        Assert.Contains("HTTP/1.1 200 OK", reverse.Out);
        Assert.Contains("hello fullchain", reverse.Out);

        var exchanges = await cli.RunAsync("exchanges", "1");
        Assert.Equal(0, exchanges.Exit);
        Assert.Contains("GET", exchanges.Out);
        Assert.Contains("http://example.com/index.html", exchanges.Out);

        // 7) 六种导出格式
        var pcapngPath = cli.Workspace.FilePath("out.pcapng");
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
            Assert.Equal(0, exported.Exit);
            Assert.True(new FileInfo(path).Length > 0, $"export {path} should not be empty");
        }

        var harText = await File.ReadAllTextAsync(harPath, ct);
        using (var har = JsonDocument.Parse(harText))
        {
            Assert.Equal("1.2", har.RootElement.GetProperty("log").GetProperty("version").GetString());
            Assert.Contains("http://example.com/index.html", harText);
        }

        var jsonText = await File.ReadAllTextAsync(jsonPath, ct);
        using (var json = JsonDocument.Parse(jsonText))
        {
            Assert.Equal("netlens.packets/1", json.RootElement.GetProperty("format").GetString());
            Assert.Equal(3, json.RootElement.GetProperty("packetCount").GetInt32());
            Assert.Equal(3, json.RootElement.GetProperty("packets").GetArrayLength());
        }

        var csvLines = await File.ReadAllLinesAsync(csvPath, ct);
        Assert.True(csvLines.Length >= 4, $"csv should have header + 3 rows, got {csvLines.Length} lines");
        Assert.StartsWith("sequence,", csvLines[0], StringComparison.Ordinal);
        var curlText = await File.ReadAllTextAsync(curlPath, ct);
        Assert.Contains("curl", curlText);
        var mdText = await File.ReadAllTextAsync(mdPath, ct);
        Assert.Contains("NetLens", mdText);

        // 8) 回导 pcapng：会话隔离且包数一致
        var reimport = await cli.RunAsync("import", pcapngPath, "--name", "reimport");
        Assert.Equal(0, reimport.Exit);
        Assert.Contains("Import finished: session 2 (reimport)", reimport.Out);
        Assert.Contains("Packets: 3", reimport.Out);

        var listAfter = await cli.RunAsync("list");
        Assert.Equal(0, listAfter.Exit);
        Assert.Contains("2 session(s).", listAfter.Out);
    }

    [Fact]
    public async Task InvalidInputs_ReturnStructuredErrors_AndLeaveNoPartialPackets()
    {
        var cases = new (string Name, byte[] Bytes)[]
        {
            ("empty.bin", []),
            ("badmagic.pcap", FullChainData.BadMagic()),
            ("truncated-header.pcap", FullChainData.TruncatedGlobalHeader()),
            ("truncated-packet.pcap", FullChainData.TruncatedPacketData()),
        };

        foreach (var (name, bytes) in cases)
        {
            using var cli = new CliSession();
            var path = cli.Workspace.WriteFile(name, bytes);

            var import = await cli.RunAsync("import", path, "--name", name);
            Assert.True(import.Exit == 1, $"{name}: expected exit 1, got {import.Exit}; out={import.Out}; err={import.Err}");
            Assert.Equal(string.Empty, import.Out);
            Assert.Contains("Error [", import.Err);

            // 失败导入不得留下任何包数据；库中仅可能存在 Closed / 0 包的收尾会话（审计项 AUD-01）。
            using (var store = new SqliteSessionStore(cli.DbPath))
            {
                var sessions = await store.ListSessionsAsync(TestContext.Current.CancellationToken);
                foreach (var session in sessions)
                {
                    Assert.Equal(SessionState.Closed, session.State);
                    Assert.Equal(0, session.PacketCount);
                    Assert.Equal(0, await store.CountPacketsAsync(session.Id, TestContext.Current.CancellationToken));
                }
            }

            var missing = await cli.RunAsync("import", cli.Workspace.FilePath("not-there.pcap"));
            Assert.Equal(1, missing.Exit);
            Assert.NotEmpty(missing.Err);

            var directory = await cli.RunAsync("import", cli.Workspace.Root);
            Assert.Equal(1, directory.Exit);
            Assert.NotEmpty(directory.Err);
        }
    }

    [Fact]
    public async Task EdgeFrames_ImportAndDetail_StayStable_AndRoundTripThroughPcapng()
    {
        using var cli = new CliSession();
        var pcap = cli.Workspace.WriteFile("edge.pcap", FullChainData.EdgeFramePcap());

        var import = await cli.RunAsync("import", pcap, "--name", "edge");
        Assert.Equal(0, import.Exit);
        Assert.Contains("import finished", import.Out, StringComparison.OrdinalIgnoreCase);

        var show = await cli.RunAsync("show", "1", "--limit", "20");
        Assert.Equal(0, show.Exit);

        for (var id = 1; id <= 7; id++)
        {
            var detail = await cli.RunAsync("packet", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(detail.Exit == 0, $"packet {id} failed: {detail.Err}");
            Assert.Contains($"Packet {id} ", detail.Out);
        }

        var exportPath = cli.Workspace.FilePath("edge-out.pcapng");
        var export = await cli.RunAsync("export", "1", exportPath);
        Assert.Equal(0, export.Exit);

        var reimport = await cli.RunAsync("import", exportPath, "--name", "edge-back");
        Assert.Equal(0, reimport.Exit);
        Assert.Contains("Packets: 7", reimport.Out);
    }

    [Fact]
    public async Task EmptyPcap_ImportsZeroPacketSession_AndReadOnlyCommandsHandleEmpty()
    {
        using var cli = new CliSession();
        var pcap = cli.Workspace.WriteFile("empty-valid.pcap", FullChainData.EmptyPcap());

        var import = await cli.RunAsync("import", pcap, "--name", "empty-session");
        Assert.Equal(0, import.Exit);
        Assert.Contains("Import finished: session 1 (empty-session)", import.Out);
        Assert.Contains("Packets: 0", import.Out);

        var show = await cli.RunAsync("show", "1");
        Assert.Equal(0, show.Exit);
        Assert.Contains("0 row(s) on this page.", show.Out);

        var flows = await cli.RunAsync("flows", "1");
        Assert.Equal(0, flows.Exit);
        Assert.Contains("0 flow(s).", flows.Out);

        var pcapngPath = cli.Workspace.FilePath("empty-out.pcapng");
        var export = await cli.RunAsync("export", "1", pcapngPath);
        Assert.Equal(0, export.Exit);
        Assert.True(File.Exists(pcapngPath));

        var reimport = await cli.RunAsync("import", pcapngPath, "--name", "empty-back");
        Assert.Equal(0, reimport.Exit);
        Assert.Contains("Packets: 0", reimport.Out);
    }

    [Fact]
    public async Task SqlLikeSessionName_AndMaliciousFilterText_DoNotDamageDatabase()
    {
        using var cli = new CliSession();
        var pcap = cli.Workspace.WriteFile("chain.pcap", FullChainData.BuildChainPcap());
        const string hostileName = "x'); DROP TABLE packets;-- 测试 🚀";

        var import = await cli.RunAsync("import", pcap, "--name", hostileName);
        Assert.Equal(0, import.Exit);
        Assert.Contains("Packets: 3", import.Out);

        var list = await cli.RunAsync("list");
        Assert.Equal(0, list.Exit);
        Assert.Contains(hostileName, list.Out);

        // SQL / 逻辑注入样式的过滤表达式：只应返回校验错误或空结果，不得破坏库表。
        foreach (var expression in new[] { "http' OR '1'='1", "http and", "ip.src == \"'; DROP TABLE packets;--\"" })
        {
            var filtered = await cli.RunAsync("show", "1", "--filter", expression);
            Assert.True(filtered.Exit is 0 or 1 or 2, $"unexpected exit {filtered.Exit} for {expression}");
            Assert.DoesNotContain("Unhandled exception", filtered.Combined);
        }

        // 后续命令仍能读到原始 3 个包，且可继续导入新会话
        var show = await cli.RunAsync("show", "1", "--limit", "10");
        Assert.Equal(0, show.Exit);
        Assert.Contains("3 row(s) on this page.", show.Out);

        var second = await cli.RunAsync("import", pcap, "--name", "after-hostile");
        Assert.Equal(0, second.Exit);
        Assert.Contains("Import finished: session 2", second.Out);
    }

    [Fact]
    public async Task ExportRejectsUnknownFormatAndInvalidNumber_AsUsageErrors()
    {
        using var cli = new CliSession();
        var pcap = cli.Workspace.WriteFile("chain.pcap", FullChainData.BuildChainPcap());
        Assert.Equal(0, (await cli.RunAsync("import", pcap, "--name", "chain")).Exit);

        var badFormat = await cli.RunAsync("export", "1", cli.Workspace.FilePath("x.xml"), "--format", "xml");
        Assert.Equal(2, badFormat.Exit);
        Assert.Equal(string.Empty, badFormat.Out);
        Assert.NotEmpty(badFormat.Err);

        var badMaxBody = await cli.RunAsync("export", "1", cli.Workspace.FilePath("x.har"), "--max-body", "-1");
        Assert.Equal(2, badMaxBody.Exit);
        Assert.NotEmpty(badMaxBody.Err);

        var missingSession = await cli.RunAsync("export", "999", cli.Workspace.FilePath("none.har"));
        Assert.Equal(1, missingSession.Exit);
        Assert.NotEmpty(missingSession.Err);
    }

    [Fact]
    public async Task ConcurrentLocalClients_FreshDatabase_AllServicesInitialiseAndRemainConsistent()
    {
        using var workspace = new TempWorkspace();
        var pcap = workspace.WriteFile("chain.pcap", FullChainData.BuildChainPcap());
        var ct = TestContext.Current.CancellationToken;

        // 模拟多个本地 CLI 客户端同时首次打开同一个新库（迁移 / WAL 初始化竞争）。
        var tasks = Enumerable.Range(0, 6).Select(async index =>
        {
            var result = await CliSession.RunOnAsync(workspace.DbPath, "import", pcap, "--name", $"client-{index}");
            return (index, result);
        });
        var results = await Task.WhenAll(tasks);

        var failures = results.Where(pair => pair.result.Exit != 0).Select(pair => $"client-{pair.index}: {pair.result.Err}").ToArray();
        Assert.True(failures.Length == 0, "concurrent fresh-db imports failed:/n" + string.Join("\n", failures));

        var list = await CliSession.RunOnAsync(workspace.DbPath, "list");
        Assert.Equal(0, list.Exit);
        Assert.Contains("6 session(s).", list.Out);

        // 并发读取同时进行：每个客户端看到完整 6 个会话、无锁超时
        var reads = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            var listed = await CliSession.RunOnAsync(workspace.DbPath, "list");
            var shown = await CliSession.RunOnAsync(workspace.DbPath, "show", "1", "--limit", "10");
            return (listed, shown);
        }));
        Assert.All(reads, pair =>
        {
            Assert.Equal(0, pair.listed.Exit);
            Assert.Contains("6 session(s).", pair.listed.Out);
            Assert.Equal(0, pair.shown.Exit);
            Assert.Contains("3 row(s) on this page.", pair.shown.Out);
        });
    }

    [Fact]
    public async Task ConcurrentReadsWhileImporting_MixedPcap_NoLockErrorsOrCorruptRows()
    {
        using var workspace = new TempWorkspace();
        var seed = workspace.WriteFile("seed.pcap", FullChainData.BuildChainPcap());
        var seedImport = await CliSession.RunOnAsync(workspace.DbPath, "import", seed, "--name", "seed");
        Assert.Equal(0, seedImport.Exit);

        var big = workspace.WriteFile("mixed.pcap", FullChainData.BuildMixedPcap(240));
        var importTask = CliSession.RunOnAsync(workspace.DbPath, "import", big, "--name", "mixed");
        var readerTasks = Enumerable.Range(0, 6).Select(async _ =>
        {
            await Task.Yield();
            var list = await CliSession.RunOnAsync(workspace.DbPath, "list");
            var show = await CliSession.RunOnAsync(workspace.DbPath, "show", "1", "--limit", "10");
            return (list, show);
        });

        var import = await importTask;
        var readers = await Task.WhenAll(readerTasks);

        Assert.Equal(0, import.Exit);
        Assert.Contains("Import finished: session 2 (mixed)", import.Out);
        Assert.Contains("Packets: 240", import.Out);
        Assert.All(readers, pair =>
        {
            Assert.True(pair.list.Exit == 0, pair.list.Err);
            Assert.True(pair.show.Exit == 0, pair.show.Err);
            Assert.Contains("seed", pair.list.Out);
            Assert.Contains("3 row(s) on this page.", pair.show.Out);
        });

        var finalList = await CliSession.RunOnAsync(workspace.DbPath, "list");
        Assert.Equal(0, finalList.Exit);
        Assert.Contains("2 session(s).", finalList.Out);
        var finalShow = await CliSession.RunOnAsync(workspace.DbPath, "show", "2", "--limit", "500");
        Assert.Equal(0, finalShow.Exit);
        Assert.Contains("240 row(s) on this page.", finalShow.Out);
    }
}
