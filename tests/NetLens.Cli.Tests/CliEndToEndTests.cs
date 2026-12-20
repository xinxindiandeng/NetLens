namespace NetLens.Cli.Tests;

using System.Net;
using System.Text;
using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using Xunit;

/// <summary>
/// CLI 端到端测试：经 <see cref="CliRunner"/> 驱动真实组合根（临时 SQLite 库 + 注入伪网络接口提供者），
/// 覆盖帮助、多语言、编码、参数错误、导入/查询/导出全链路与 capture 的列表/校验/不可用分支。
/// </summary>
public sealed class CliEndToEndTests
{
    [Fact]
    public async Task Help_IsLocalizedAndAligned()
    {
        using var cli = new CliHarness();

        var zh = await cli.RunAsync(["--help"]);
        Assert.Equal(0, zh.Exit);
        Assert.Contains("NetLens CLI —— 离线抓包分析与实时抓包", zh.Out);
        Assert.Contains("命令：", zh.Out);
        Assert.Contains("capture", zh.Out);
        Assert.Contains("netlens <命令> --help", zh.Out);
        Assert.Contains("全局选项", zh.Out);
        Assert.Equal(string.Empty, zh.Err);

        var en = await cli.RunAsync(["--help", "--lang", "en"]);
        Assert.Equal(0, en.Exit);
        Assert.Contains("NetLens CLI - offline capture analysis and live capture", en.Out);
        Assert.Contains("Commands:", en.Out);
        Assert.Contains("Live console capture", en.Out);
        Assert.Contains("netlens <command> --help", en.Out);

        var captureHelp = await cli.RunAsync(["help", "capture", "--lang", "en"]);
        Assert.Equal(0, captureHelp.Exit);
        Assert.Contains("netlens capture [options]", captureHelp.Out);
        Assert.Contains("--bpf <expr>", captureHelp.Out);
        Assert.Contains("--no-promisc", captureHelp.Out);
        Assert.Contains("Global options", captureHelp.Out);

        var zhCaptureHelp = await cli.RunAsync(["capture", "--help"]);
        Assert.Equal(0, zhCaptureHelp.Exit);
        Assert.Contains("netlens capture [选项]", zhCaptureHelp.Out);
        Assert.Contains("控制台实时抓包", zhCaptureHelp.Out);
    }

    [Fact]
    public async Task CommandAbbreviations_WorkEndToEndInBothLanguages()
    {
        using var cli = new CliHarness();

        // 别名与唯一前缀：ls → list、cap --help → capture 帮助、? ls → list 帮助。
        var ls = await cli.RunAsync(["ls", "--lang", "en"]);
        Assert.Equal(0, ls.Exit);
        Assert.Contains("0 session(s).", ls.Out);

        var capHelp = await cli.RunAsync(["cap", "--help", "--lang", "en"]);
        Assert.Equal(0, capHelp.Exit);
        Assert.Contains("netlens capture [options]", capHelp.Out);
        Assert.Contains("Aliases: cap", capHelp.Out);

        var helpAlias = await cli.RunAsync(["?", "ls", "--lang", "en"]);
        Assert.Equal(0, helpAlias.Exit);
        Assert.Contains("netlens list [options]", helpAlias.Out);
        Assert.Contains("Aliases: ls", helpAlias.Out);

        var general = await cli.RunAsync(["--help", "--lang", "en"]);
        Assert.Contains("capture (cap)", general.Out);
        Assert.Contains("list (ls)", general.Out);
        Assert.Contains("help (h, ?)", general.Out);
        Assert.Contains("Hint: commands may be shortened", general.Out);

        // 歧义前缀：列出候选并提示用法，退出码 2，不执行任何命令。
        var ambiguousEn = await cli.RunAsync(["ex", "--lang", "en"]);
        Assert.Equal(2, ambiguousEn.Exit);
        Assert.Equal(string.Empty, ambiguousEn.Out);
        Assert.Contains("Usage error: Ambiguous command: ex (matches: exchange, exchanges, export)", ambiguousEn.Err);
        Assert.Contains("Run 'netlens --help' for usage.", ambiguousEn.Err);

        var ambiguousZh = await cli.RunAsync(["f"]);
        Assert.Equal(2, ambiguousZh.Exit);
        Assert.Contains("用法错误：命令有歧义：f（可匹配：flows, follow）", ambiguousZh.Err);

        var unknown = await cli.RunAsync(["zzz"]);
        Assert.Equal(2, unknown.Exit);
        Assert.Contains("未知命令：zzz", unknown.Err);
    }

    [Fact]
    public async Task ParseErrors_AreLocalized_WithExitCode2()
    {
        using var cli = new CliHarness();

        var zh = await cli.RunAsync(["show"]);
        Assert.Equal(2, zh.Exit);
        Assert.Equal(string.Empty, zh.Out);
        Assert.Contains("用法错误：缺少必填参数 <sessionId>。", zh.Err);

        var en = await cli.RunAsync(["show", "--lang", "en"]);
        Assert.Equal(2, en.Exit);
        Assert.Contains("Usage error: Missing required argument <sessionId>.", en.Err);

        var unknown = await cli.RunAsync(["bogus", "--lang", "en"]);
        Assert.Equal(2, unknown.Exit);
        Assert.Contains("Usage error: Unknown command: bogus", unknown.Err);
        Assert.Contains("Run 'netlens --help' for usage.", unknown.Err);

        var unknownOption = await cli.RunAsync(["show", "1", "--show", "--lang", "en"]);
        Assert.Equal(2, unknownOption.Exit);
        Assert.Contains("Unknown option: --show", unknownOption.Err);

        var missingValue = await cli.RunAsync(["show", "1", "--limit", "--lang", "en"]);
        Assert.Equal(2, missingValue.Exit);
        Assert.Contains("Option --limit requires a value.", missingValue.Err);

        var badLang = await cli.RunAsync(["list", "--lang", "fr"]);
        Assert.Equal(2, badLang.Exit);
        Assert.Contains("不支持的语言：fr", badLang.Err);

        var badEncoding = await cli.RunAsync(["list", "--encoding", "no-such-encoding", "--lang", "en"]);
        Assert.Equal(2, badEncoding.Exit);
        Assert.Contains("Unsupported output encoding: no-such-encoding", badEncoding.Err);
    }

    [Fact]
    public async Task LanguageAndEncoding_AreSwitchedByGlobalOptions()
    {
        using var cli = new CliHarness();
        var applied = new List<int>();

        var result = await cli.RunAsync(
            ["list", "--lang", "en", "--encoding", "gbk"],
            applyEncoding: encoding => applied.Add(encoding.CodePage));

        Assert.Equal(0, result.Exit);
        Assert.Equal([936], applied);
        Assert.Contains("Name", result.Out);
        Assert.Contains("0 session(s).", result.Out);
        Assert.Contains("Hint: no sessions yet", result.Out);

        var fromEnvironment = await cli.RunAsync(["list"], environmentLanguage: "en");
        Assert.Equal(0, fromEnvironment.Exit);
        Assert.Contains("0 session(s).", fromEnvironment.Out);
    }

    [Fact]
    public async Task ImportQueryFlowExchangeExport_RoundTrip_WorksInBothLanguages()
    {
        using var cli = new CliHarness();
        var sample = FindSample("demo.pcap");

        var import = await cli.RunAsync(["import", sample, "--db", cli.DbPath, "--name", "demo", "--show", "--limit", "1"]);
        Assert.Equal(0, import.Exit);
        Assert.Contains("导入完成：会话 1（demo）", import.Out);
        Assert.Contains("包数：2  字节：198", import.Out);
        Assert.Contains("本页 1 条，下一页 --after 1。", import.Out);
        Assert.Contains("Ethernet", import.Out);

        var list = await cli.RunAsync(["list", "--db", cli.DbPath]);
        Assert.Equal(0, list.Exit);
        Assert.Contains("共 1 个会话。", list.Out);
        Assert.Contains("demo", list.Out);

        var show = await cli.RunAsync(["show", "1", "--db", cli.DbPath, "--limit", "5", "--lang", "en"]);
        Assert.Equal(0, show.Exit);
        Assert.Contains("Seq Time", show.Out);
        Assert.Contains("Http1", show.Out);
        Assert.Contains("2 row(s) on this page.", show.Out);

        var packet = await cli.RunAsync(["packet", "1", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, packet.Exit);
        Assert.Contains("Packet 1 (session 1, seq 1)", packet.Out);
        Assert.Contains("Top protocol:", packet.Out);

        var flows = await cli.RunAsync(["flows", "1", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, flows.Exit);
        Assert.Contains("Flow key", flows.Out);
        Assert.Contains("2 flow(s).", flows.Out);

        var exchanges = await cli.RunAsync(["exchanges", "1", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, exchanges.Exit);
        Assert.Contains("Exchange", exchanges.Out);
        Assert.Contains("GET", exchanges.Out);
        Assert.Contains("http://example.com/index.html", exchanges.Out);

        var exchange = await cli.RunAsync(["exchange", "1", "1", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, exchange.Exit);
        Assert.Contains("Exchange 1 (flow 1", exchange.Out);
        Assert.Contains("Request: GET http://example.com/index.html", exchange.Out);
        Assert.Contains("Response: none", exchange.Out);

        var exportPath = Path.Combine(cli.Root, "out.pcapng");
        var export = await cli.RunAsync(["export", "1", exportPath, "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, export.Exit);
        Assert.Contains("Export finished: session 1", export.Out);
        Assert.True(new FileInfo(exportPath).Length > 0);
    }

    [Fact]
    public async Task ExportHar_ByExtensionOrFormat_WritesHarAndRejectsInvalidFormat()
    {
        using var cli = new CliHarness();
        var sample = FindSample("demo.pcap");
        var import = await cli.RunAsync(["import", sample, "--db", cli.DbPath, "--name", "har"]);
        Assert.Equal(0, import.Exit);

        var harPath = Path.Combine(cli.Root, "demo.har");
        var byExtension = await cli.RunAsync(["export", "1", harPath, "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, byExtension.Exit);
        Assert.Contains("Export finished: session 1", byExtension.Out);
        Assert.Contains("Har", byExtension.Out);
        var harText = await File.ReadAllTextAsync(harPath, TestContext.Current.CancellationToken);
        Assert.Contains("\"version\": \"1.2\"", harText);
        Assert.Contains("\"url\": \"http://example.com/index.html\"", harText);
        Assert.Contains("\"status\": 0", harText);
        Assert.Contains("\"_error\": \"no-response\"", harText);

        var forcedPath = Path.Combine(cli.Root, "demo.json");
        var forced = await cli.RunAsync(["export", "1", forcedPath, "--format", "har", "--no-bodies", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(0, forced.Exit);
        Assert.Contains("\"version\": \"1.2\"", await File.ReadAllTextAsync(forcedPath, TestContext.Current.CancellationToken));

        var invalid = await cli.RunAsync(["export", "1", harPath, "--format", "xml", "--db", cli.DbPath, "--lang", "en"]);
        Assert.Equal(2, invalid.Exit);
        Assert.Equal(string.Empty, invalid.Out);
        Assert.Contains("--format must be one of: pcapng, har, json, csv.", invalid.Err);

        var help = await cli.RunAsync(["help", "export", "--lang", "en"]);
        Assert.Equal(0, help.Exit);
        Assert.Contains("--format <pcapng|har|json|csv>", help.Out);
        Assert.Contains("--no-bodies", help.Out);
    }

    [Fact]
    public async Task ImportHar_ReplaysIntoSession_AndJsonCsvExportsWorkByExtensionOrFormat()
    {
        using var cli = new CliHarness();
        var ct = TestContext.Current.CancellationToken;
        var harPath = Path.Combine(cli.Root, "one.har");
        await File.WriteAllTextAsync(harPath, OneEntryHar, ct);
        // 内容嗅探：非 .har 扩展名但只要跳过空白后以 '{' 开头也按 HAR 导入。
        var sniffPath = Path.Combine(cli.Root, "payload.txt");
        await File.WriteAllTextAsync(sniffPath, "\uFEFF  \n" + OneEntryHar, ct);

        var import = await cli.RunAsync(["import", harPath, "--name", "web", "--show", "--limit", "3", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, import.Exit);
        Assert.Contains("Import finished: session 1 (web)", import.Out);
        Assert.Contains("Packets: 8", import.Out);

        var sniffed = await cli.RunAsync(["import", sniffPath, "--name", "sniffed", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, sniffed.Exit);
        Assert.Contains("Import finished: session 2 (sniffed)", sniffed.Out);

        // 查询链路：事务列表/详情、搜索都基于导入的包与索引工作。
        var exchanges = await cli.RunAsync(["exchanges", "1", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, exchanges.Exit);
        Assert.Contains("GET", exchanges.Out);
        Assert.Contains("http://api.example.com/hello?x=1", exchanges.Out);
        Assert.Contains("200", exchanges.Out);

        var exchange = await cli.RunAsync(["exchange", "1", "1", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, exchange.Exit);
        Assert.Contains("Request: GET http://api.example.com/hello?x=1", exchange.Out);
        Assert.Contains("hello world", exchange.Out);

        var search = await cli.RunAsync(["search", "1", "hello", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, search.Exit);
        Assert.Contains("hello", search.Out);
        Assert.DoesNotContain("0 hit(s)", search.Out);

        // 结构化导出：扩展名推断（.json / .csv）与显式 --format 均可。
        var jsonPath = Path.Combine(cli.Root, "out.json");
        var json = await cli.RunAsync(["export", "1", jsonPath, "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, json.Exit);
        Assert.Contains("Export finished: session 1", json.Out);
        Assert.Contains("Json", json.Out);
        var jsonText = await File.ReadAllTextAsync(jsonPath, ct);
        Assert.Contains("\"format\": \"netlens.packets/1\"", jsonText);
        Assert.Contains("\"packetCount\": 8", jsonText);
        Assert.Contains("\"application\": \"http\"", jsonText);

        var csvPath = Path.Combine(cli.Root, "out.csv");
        var csv = await cli.RunAsync(["export", "1", csvPath, "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, csv.Exit);
        Assert.Contains("Csv", csv.Out);
        var csvText = await File.ReadAllTextAsync(csvPath, ct);
        Assert.StartsWith("sequence,time,src,dst,transport,top_protocol,application,length,original_length,direction,flow_id,verdict,app_id,app_name,pid,instance,source,confidence,state,logical_app_id\r\n", csvText, StringComparison.Ordinal);
        Assert.Contains("192.0.2.10:", csvText);

        var forcedPath = Path.Combine(cli.Root, "forced.dat");
        var forced = await cli.RunAsync(["export", "1", forcedPath, "--format", "json", "--lang", "en", "--db", cli.DbPath]);
        Assert.Equal(0, forced.Exit);
        Assert.Contains("\"packetCount\": 8", await File.ReadAllTextAsync(forcedPath, ct));

        var importHelp = await cli.RunAsync(["help", "import", "--lang", "en"]);
        Assert.Equal(0, importHelp.Exit);
        Assert.Contains("pcap/pcapng/HAR", importHelp.Out);
    }

    private const string OneEntryHar = """
        {"log":{"version":"1.2","creator":{"name":"test","version":"1.0"},"entries":[{"startedDateTime":"2026-06-10T09:00:00Z","time":12,"request":{"method":"GET","url":"http://api.example.com/hello?x=1","httpVersion":"HTTP/1.1","headers":[{"name":"Host","value":"api.example.com"}]},"response":{"status":200,"statusText":"OK","httpVersion":"HTTP/1.1","headers":[{"name":"Content-Type","value":"text/plain"}],"content":{"size":11,"mimeType":"text/plain","text":"hello world"}},"timings":{"wait":5},"serverIPAddress":"10.0.0.2"}]}}
        """;

    [Fact]
    public async Task CommandFailure_PrintsStructuredErrorAndReturns1()
    {
        using var cli = new CliHarness();

        var result = await cli.RunAsync(["show", "999", "--db", cli.DbPath, "--lang", "en"]);

        Assert.Equal(1, result.Exit);
        Assert.Equal(string.Empty, result.Out);
        Assert.Contains("Error [", result.Err);
        Assert.Contains("storage.session.not_found", result.Err);
    }

    [Fact]
    public async Task CaptureList_RendersInterfacesInBothLanguages()
    {
        using var cli = new CliHarness();
        var provider = new FakeInterfaceProvider();

        var en = await cli.RunAsync(["capture", "--list", "--lang", "en"], provider: provider);
        Assert.Equal(0, en.Exit);
        Assert.Contains("# Name", en.Out);
        Assert.Contains("Intel Wi-Fi 6E AX210", en.Out);
        Assert.Contains("192.168.0.10, fe80::1", en.Out);
        Assert.Contains("loopback", en.Out);
        Assert.Contains("down", en.Out);
        Assert.Contains(@"\Device\NPF_Loopback", en.Out);
        Assert.Contains("3 interface(s)", en.Out);

        var zh = await cli.RunAsync(["capture", "--list"], provider: provider);
        Assert.Equal(0, zh.Exit);
        Assert.Contains("序号 名称", zh.Out);
        Assert.Contains("环回", zh.Out);
        Assert.Contains("未启用", zh.Out);
        Assert.Contains("共 3 个接口", zh.Out);
    }

    [Fact]
    public async Task CaptureList_HandlesUnavailableDriverAndEmptyList()
    {
        using var cli = new CliHarness();

        var unavailable = await cli.RunAsync(["capture", "--list"], provider: FakeInterfaceProvider.Unavailable("未检测到 Npcap（wpcap.dll）"));
        Assert.Equal(1, unavailable.Exit);
        Assert.Equal(string.Empty, unavailable.Out);
        Assert.Contains("抓包驱动不可用：未检测到 Npcap（wpcap.dll）", unavailable.Err);

        var empty = await cli.RunAsync(["capture", "--list", "--lang", "en"], provider: FakeInterfaceProvider.Empty());
        Assert.Equal(0, empty.Exit);
        Assert.Contains("No capturable network interfaces found.", empty.Out);
    }

    [Theory]
    [InlineData(new[] { "capture", "--promisc", "--no-promisc" }, "不能同时使用")]
    [InlineData(new[] { "capture", "--snaplen", "10" }, "需要介于 68 到 262144 之间")]
    [InlineData(new[] { "capture", "--snaplen", "abc" }, "--snaplen 需要整数")]
    [InlineData(new[] { "capture", "--duration", "0" }, "--duration 需要大于 0 的数字")]
    [InlineData(new[] { "capture", "--duration", "abc" }, "--duration 需要大于 0 的数字")]
    [InlineData(new[] { "capture", "--max", "-1" }, "--max 需要正整数")]
    public async Task Capture_InvalidArguments_AreRejectedBeforeCapture(string[] args, string expectedError)
    {
        using var cli = new CliHarness();

        var result = await cli.RunAsync(args);

        Assert.Equal(2, result.Exit);
        Assert.Equal(string.Empty, result.Out);
        Assert.Contains("用法错误：", result.Err);
        Assert.Contains(expectedError, result.Err);
    }

    [Fact]
    public async Task Capture_UnavailableDriver_FailsWithoutStartingBanner()
    {
        using var cli = new CliHarness();

        var result = await cli.RunAsync(["capture", "--lang", "en"], provider: FakeInterfaceProvider.Unavailable("Npcap not installed"));

        Assert.Equal(1, result.Exit);
        Assert.Equal(string.Empty, result.Out);
        Assert.Contains("capture.interface.unavailable", result.Err);
        Assert.DoesNotContain("Capturing on interface", result.Out + result.Err);
    }

    private static string FindSample(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "samples", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"找不到测试样例 samples/{fileName}");
    }

    private sealed class CliHarness : IDisposable
    {
        public CliHarness()
        {
            Root = Path.Combine(Path.GetTempPath(), "netlens-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            DbPath = Path.Combine(Root, "netlens.db");
        }

        public string Root { get; }

        public string DbPath { get; }

        public async Task<(int Exit, string Out, string Err)> RunAsync(
            string[] args,
            INetworkInterfaceProvider? provider = null,
            Action<Encoding>? applyEncoding = null,
            string? environmentLanguage = null)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var fake = provider ?? new FakeInterfaceProvider();
            var exit = await CliRunner.RunAsync(
                args,
                output,
                error,
                applyEncoding,
                autoEncoding: null,
                buildGraph: databasePath => CliComposition.Build(databasePath ?? DbPath, fake),
                environmentLanguage: environmentLanguage,
                ct: TestContext.Current.CancellationToken);
            return (exit, output.ToString(), error.ToString());
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // SQLite 文件句柄偶发延迟释放时忽略清理失败（临时目录）。
            }
        }
    }

    private sealed class FakeInterfaceProvider : INetworkInterfaceProvider
    {
        private readonly IReadOnlyList<NetworkInterfaceInfo> _interfaces;
        private readonly string? _primary;
        private readonly bool _available;
        private readonly string? _reason;

        public FakeInterfaceProvider()
            : this(
                [
                    new NetworkInterfaceInfo(@"\Device\NPF_{WIFI}", "Intel Wi-Fi 6E AX210", "Wi-Fi adapter", IsLoopback: false, IsUp: true, Addresses: ["192.168.0.10", "fe80::1"]),
                    new NetworkInterfaceInfo(@"\Device\NPF_Loopback", "Adapter for loopback traffic capture", null, IsLoopback: true, IsUp: true, Addresses: ["::1", "127.0.0.1"]),
                    new NetworkInterfaceInfo(@"\Device\NPF_DOWN", "Down NIC", null, IsLoopback: false, IsUp: false, Addresses: []),
                ],
                @"\Device\NPF_{WIFI}",
                available: true,
                reason: null)
        {
        }

        private FakeInterfaceProvider(IReadOnlyList<NetworkInterfaceInfo> interfaces, string? primary, bool available, string? reason)
        {
            _interfaces = interfaces;
            _primary = primary;
            _available = available;
            _reason = reason;
        }

        public static FakeInterfaceProvider Unavailable(string reason) => new([], null, available: false, reason);

        public static FakeInterfaceProvider Empty() => new([], null, available: true, reason: null);

        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => _interfaces;

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [];

        public string? DetectPrimaryInterface() => _primary;

        public bool IsAvailable(out string? reason)
        {
            reason = _reason;
            return _available;
        }
    }
}
