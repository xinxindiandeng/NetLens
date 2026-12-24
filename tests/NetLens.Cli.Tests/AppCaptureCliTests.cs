namespace NetLens.Cli.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Runtime.CompilerServices;
using NetLens.Cli.Commands;
using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using Xunit;

/// <summary>
/// CLI 应用选择端到端测试：<c>netlens apps</c> 列表、<c>capture --app</c> 选择器校验/错误、
/// 以及注入伪抓包源 + 伪进程目录 + 伪连接表后的按应用实时抓包过滤与进程列输出。
/// </summary>
public sealed class AppCaptureCliTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo ChromeClone = new(101, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);

    private static readonly ConnectionOwnerEntry ChromeTcp = new(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);
    private static readonly ConnectionOwnerEntry ChromeUdp = new(ProtocolId.Udp, IPAddress.Parse("10.0.0.1"), 53000, IPAddress.Any, 0, 100);
    private static readonly ConnectionOwnerEntry NotepadTcp = new(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 22222, IPAddress.Parse("10.0.0.3"), 443, 200);
    private static readonly ConnectionOwnerEntry WorkerTcp = new(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 15000, IPAddress.Parse("10.0.0.9"), 9000, 150);

    [Fact]
    public async Task Apps_Command_ListsProcessesInBothLanguages()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture { Applications = { Notepad, Chrome, Worker } };

        var zh = await harness.RunAsync(["apps"], fixture);
        Assert.Equal(0, zh.Exit);
        Assert.Equal(string.Empty, zh.Err);
        Assert.Contains("序号", zh.Out);
        Assert.Contains("PID", zh.Out);
        Assert.Contains("路径", zh.Out);
        Assert.Contains("chrome.exe", zh.Out);
        Assert.Contains(@"C:\Program Files\Google\Chrome\Application\chrome.exe", zh.Out);
        Assert.Contains("共 3 个进程", zh.Out);
        Assert.True(zh.Out.IndexOf("chrome.exe", StringComparison.Ordinal) < zh.Out.IndexOf("notepad.exe", StringComparison.Ordinal));
        Assert.True(zh.Out.IndexOf("notepad.exe", StringComparison.Ordinal) < zh.Out.IndexOf("worker.exe", StringComparison.Ordinal));

        var en = await harness.RunAsync(["apps", "--lang", "en"], fixture);
        Assert.Equal(0, en.Exit);
        Assert.Contains("Name", en.Out);
        Assert.Contains("Path", en.Out);
        Assert.Contains("3 process(es)", en.Out);
        Assert.Contains("--app", en.Out);
    }

    [Fact]
    public async Task Apps_Command_HandlesUnavailableAndEmpty()
    {
        using var harness = new AppCliHarness();

        var unavailable = await harness.RunAsync(["apps"], new Fixture { CatalogAvailable = false, CatalogReason = "当前平台不支持" });
        Assert.Equal(1, unavailable.Exit);
        Assert.Equal(string.Empty, unavailable.Out);
        Assert.Contains("应用枚举不可用：当前平台不支持", unavailable.Err);

        var empty = await harness.RunAsync(["apps", "--lang", "en"], new Fixture());
        Assert.Equal(0, empty.Exit);
        Assert.Contains("No running application processes found.", empty.Out);
    }

    [Fact]
    public async Task Help_IncludesAppsCommandAndApplicationOptions()
    {
        using var harness = new AppCliHarness();

        var general = await harness.RunAsync(["--help", "--lang", "en"], new Fixture());
        Assert.Equal(0, general.Exit);
        Assert.Contains("apps", general.Out);
        Assert.Contains("List running application processes", general.Out);

        var capture = await harness.RunAsync(["help", "capture", "--lang", "en"], new Fixture());
        Assert.Equal(0, capture.Exit);
        Assert.Contains("--app <selector>", capture.Out);
        Assert.Contains("--children", capture.Out);
        Assert.Contains("--iface <selector>", capture.Out);

        var zhCapture = await harness.RunAsync(["capture", "--help"], new Fixture());
        Assert.Equal(0, zhCapture.Exit);
        Assert.Contains("--app <selector>", zhCapture.Out);
        Assert.Contains("--children", zhCapture.Out);
    }

    [Fact]
    public async Task Capture_ChildrenWithoutApp_IsUsageError()
    {
        using var harness = new AppCliHarness();

        var zh = await harness.RunAsync(["capture", "--children"], new Fixture());
        Assert.Equal(2, zh.Exit);
        Assert.Equal(string.Empty, zh.Out);
        Assert.Contains("用法错误：", zh.Err);
        Assert.Contains("「--children」需要与 --app 一起使用。", zh.Err);

        var en = await harness.RunAsync(["capture", "--children", "--lang", "en"], new Fixture());
        Assert.Equal(2, en.Exit);
        Assert.Contains("--children requires --app to be specified.", en.Err);
    }

    [Fact]
    public async Task Capture_InvalidAppSelectors_FailBeforeStartingCapture()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture { Applications = { Chrome, Notepad } };

        foreach (var selector in new[] { "#99", "pid:999", @"NoSuchDir\missing" })
        {
            var result = await harness.RunAsync(["capture", "--db", harness.DbPath, "--app", selector], fixture);
            Assert.Equal(1, result.Exit);
            Assert.Equal(string.Empty, result.Out);
            Assert.Contains("capture.app.not_found", result.Err);
            Assert.DoesNotContain("Capturing on interface", result.Out + result.Err);
        }

        var invalid = await harness.RunAsync(["capture", "--db", harness.DbPath, "--app", "#0"], fixture);
        Assert.Equal(1, invalid.Exit);
        Assert.Contains("capture.app.invalid_selector", invalid.Err);

        var noCatalog = await harness.RunAsync(
            ["capture", "--db", harness.DbPath, "--app", "chrome"],
            new Fixture { CatalogAvailable = false, CatalogReason = "当前平台不支持" });
        Assert.Equal(1, noCatalog.Exit);
        Assert.Contains("capture.app.catalog_unavailable", noCatalog.Err);
    }

    [Fact]
    public async Task Capture_ByApp_FiltersPacketsShowsProcessColumnAndStoresSession()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture
        {
            Applications = { Chrome, Notepad },
            Owners = { ChromeTcp, ChromeUdp, NotepadTcp },
            Frames =
            [
                Frame(HttpGetFrame(), 0),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, []), 1),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, []), 2),
                Frame(UdpFrame([10, 0, 0, 1], [8, 8, 8, 8], 53000, 53, [1, 2, 3]), 3),
            ],
        };

        var result = await harness.RunAsync(["capture", "--db", harness.DbPath, "--iface", "1", "--app", "1", "--lang", "en"], fixture);

        Assert.Equal(0, result.Exit);
        Assert.Equal(string.Empty, result.Err);
        Assert.Contains("Target apps: 1", result.Out);
        Assert.Contains("Process", result.Out);
        Assert.Contains("chrome.exe(100)", result.Out);
        Assert.DoesNotContain("notepad.exe", result.Out);
        Assert.Contains("Capture finished:", result.Out);
        Assert.Contains("2 packet(s)", result.Out);

        var show = await harness.RunAsync(["show", "1", "--db", harness.DbPath, "--lang", "en"], fixture);
        Assert.Equal(0, show.Exit);
        Assert.Contains("2 row(s) on this page.", show.Out);

        var list = await harness.RunAsync(["list", "--db", harness.DbPath, "--lang", "en"], fixture);
        Assert.Equal(0, list.Exit);
        Assert.Contains("Application", list.Out);
    }

    [Fact]
    public async Task Capture_ByAppWithChildren_IncludesChildProcessTraffic()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture
        {
            Applications = { Chrome, Worker, Notepad },
            Owners = { ChromeTcp, WorkerTcp, NotepadTcp },
            Frames =
            [
                Frame(HttpGetFrame(), 0),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, []), 1),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, []), 2),
            ],
        };

        var result = await harness.RunAsync(["capture", "--db", harness.DbPath, "--iface", "1", "--app", "chrome", "--children"], fixture);

        Assert.Equal(0, result.Exit);
        Assert.Equal(string.Empty, result.Err);
        Assert.Contains("目标应用：chrome（含子进程）", result.Out);
        Assert.Contains("chrome.exe(100)", result.Out);
        Assert.Contains("worker.exe(150)", result.Out);
        Assert.DoesNotContain("notepad.exe", result.Out);
        Assert.Contains("包 2", result.Out);
    }

    [Fact]
    public async Task Apps_ByApp_GroupsInstancesSearchAndSystemFilter()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture { Applications = { Notepad, Chrome, ChromeClone, Worker } };

        var zh = await harness.RunAsync(["apps", "--by-app"], fixture);
        Assert.Equal(0, zh.Exit);
        Assert.Equal(string.Empty, zh.Err);
        Assert.Contains("实例数", zh.Out);
        Assert.Contains("AppID", zh.Out);
        Assert.Contains("chrome", zh.Out);
        Assert.Contains("worker", zh.Out);
        Assert.DoesNotContain("notepad", zh.Out);
        Assert.Contains("100,101", zh.Out);
        Assert.Contains("win:path:", zh.Out);
        Assert.Contains("共 2 个应用（3 个实例）", zh.Out);

        var search = await harness.RunAsync(["apps", "--by-app", "--search", "worker"], fixture);
        Assert.Equal(0, search.Exit);
        Assert.Contains("worker", search.Out);
        Assert.DoesNotContain("chrome", search.Out);
        Assert.Contains("共 1 个应用（1 个实例）", search.Out);

        var empty = await harness.RunAsync(["apps", "--by-app", "--search", "no-such"], fixture);
        Assert.Equal(0, empty.Exit);
        Assert.Contains("未发现可抓取的应用", empty.Out);

        var withSystem = await harness.RunAsync(["apps", "--by-app", "--include-system", "--lang", "en"], fixture);
        Assert.Equal(0, withSystem.Exit);
        Assert.Contains("Instances", withSystem.Out);
        Assert.Contains("notepad", withSystem.Out);
        Assert.Contains("3 app(s) (4 instance(s))", withSystem.Out);

        var unavailable = await harness.RunAsync(
            ["apps", "--by-app"],
            new Fixture { CatalogAvailable = false, CatalogReason = "当前平台不支持" });
        Assert.Equal(1, unavailable.Exit);
        Assert.Equal(string.Empty, unavailable.Out);
        Assert.Contains("应用枚举不可用：当前平台不支持", unavailable.Err);

        var searchWithoutByApp = await harness.RunAsync(["apps", "--search", "chrome"], fixture);
        Assert.Equal(2, searchWithoutByApp.Exit);
        Assert.Contains("「--search」需要与 --by-app 一起使用。", searchWithoutByApp.Err);

        var systemWithoutByApp = await harness.RunAsync(["apps", "--include-system", "--lang", "en"], fixture);
        Assert.Equal(2, systemWithoutByApp.Exit);
        Assert.Contains("--include-system requires --by-app to be specified.", systemWithoutByApp.Err);
    }

    [Fact]
    public async Task Help_IncludesAppsByAppAndCaptureExcludeOptions()
    {
        using var harness = new AppCliHarness();

        var apps = await harness.RunAsync(["help", "apps", "--lang", "en"], new Fixture());
        Assert.Equal(0, apps.Exit);
        Assert.Contains("--by-app", apps.Out);
        Assert.Contains("--search <text>", apps.Out);
        Assert.Contains("--include-system", apps.Out);

        var capture = await harness.RunAsync(["help", "capture", "--lang", "en"], new Fixture());
        Assert.Equal(0, capture.Exit);
        Assert.Contains("--exclude-app <selector>", capture.Out);
    }

    [Fact]
    public async Task Capture_ExcludeAppWithoutApp_IsUsageError()
    {
        using var harness = new AppCliHarness();

        var zh = await harness.RunAsync(["capture", "--exclude-app", "worker"], new Fixture());
        Assert.Equal(2, zh.Exit);
        Assert.Equal(string.Empty, zh.Out);
        Assert.Contains("用法错误：", zh.Err);
        Assert.Contains("「--exclude-app」需要与 --app 一起使用。", zh.Err);

        var en = await harness.RunAsync(["capture", "--exclude-app", "worker", "--lang", "en"], new Fixture());
        Assert.Equal(2, en.Exit);
        Assert.Contains("--exclude-app requires --app to be specified.", en.Err);
    }

    [Fact]
    public async Task Capture_ByAppWithExclude_FiltersTrafficAndPrintsAttributionSummary()
    {
        using var harness = new AppCliHarness();
        var fixture = new Fixture
        {
            Applications = { Chrome, Worker, Notepad },
            Owners = { ChromeTcp, WorkerTcp, NotepadTcp },
            Frames =
            [
                Frame(HttpGetFrame(), 0),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, []), 1),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, []), 2),
            ],
        };

        var zh = await harness.RunAsync(
            ["capture", "--db", harness.DbPath, "--iface", "1", "--app", "chrome", "--children", "--exclude-app", "worker"],
            fixture);
        Assert.Equal(0, zh.Exit);
        Assert.Equal(string.Empty, zh.Err);
        Assert.Contains("目标应用：chrome（含子进程） 排除应用：worker", zh.Out);
        Assert.Contains("chrome.exe(100)", zh.Out);
        Assert.DoesNotContain("worker.exe(150)", zh.Out);
        Assert.DoesNotContain("notepad.exe", zh.Out);
        Assert.Contains("抓包结束：会话 1", zh.Out);
        Assert.Contains("应用归属：会话 1 · 应用 1 个 · 已归属 1/1 包（未归属 0%）", zh.Out);

        var conflict = await harness.RunAsync(
            ["capture", "--db", harness.DbPath, "--iface", "1", "--app", "chrome", "--exclude-app", "chrome"],
            fixture);
        Assert.Equal(1, conflict.Exit);
        Assert.Equal(string.Empty, conflict.Out);
        Assert.Contains("capture.app.exclude_conflict", conflict.Err);

        using var englishHarness = new AppCliHarness();
        var en = await englishHarness.RunAsync(
            ["capture", "--db", englishHarness.DbPath, "--iface", "1", "--app", "chrome", "--children", "--exclude-app", "worker", "--lang", "en"],
            fixture);
        Assert.Equal(0, en.Exit);
        Assert.Equal(string.Empty, en.Err);
        Assert.Contains("Excluded apps: worker", en.Out);
        Assert.DoesNotContain("worker.exe(150)", en.Out);
        Assert.Contains("App attribution: session 1 · 1 app(s) · 1/1 packets attributed (0% unattributed)", en.Out);
    }

    [Fact]
    public async Task Capture_ByAppId_UsesIdentityScope_AndValidatesOptions()
    {
        using var harness = new AppCliHarness();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var fixture = new Fixture
        {
            Applications = { Chrome, Notepad },
            Owners = { ChromeTcp, NotepadTcp },
            Frames =
            [
                Frame(HttpGetFrame(), 0),
                Frame(TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, []), 1),
            ],
        };

        // 按身份抓包：自动包含该应用未来新实例（与 --app 选择器等价），标签体现「应用身份」。
        var zh = await harness.RunAsync(
            ["capture", "--db", harness.DbPath, "--iface", "1", "--app-id", chromeId],
            fixture);
        Assert.Equal(0, zh.Exit);
        Assert.Equal(string.Empty, zh.Err);
        Assert.Contains($"目标应用：应用身份：{chromeId}", zh.Out);
        Assert.Contains("chrome.exe(100)", zh.Out);
        Assert.DoesNotContain("notepad.exe", zh.Out);
        Assert.Contains("包 1", zh.Out);

        // 排除身份必须与目标身份一起使用。
        var excludeOnly = await harness.RunAsync(["capture", "--exclude-app-id", chromeId], new Fixture());
        Assert.Equal(2, excludeOnly.Exit);
        Assert.Contains("「--exclude-app-id」需要与 --app-id 一起使用。", excludeOnly.Err);

        // 未知 AppId：抓包启动前失败（应用身份无效）。
        var unknown = await harness.RunAsync(["capture", "--db", harness.DbPath, "--app-id", "win:name:nosuch"], fixture);
        Assert.Equal(1, unknown.Exit);
        Assert.Equal(string.Empty, unknown.Out);
        Assert.Contains("capture.app.not_found", unknown.Err);

        // 热更新入口需要应用目标；帮助列出身份与热更新选项。
        var scopeOnly = await harness.RunAsync(["capture", "--scope-file", "scope.txt"], new Fixture());
        Assert.Equal(2, scopeOnly.Exit);
        Assert.Contains("「--scope-file」需要与 --app 一起使用。", scopeOnly.Err);

        var help = await harness.RunAsync(["help", "capture", "--lang", "en"], new Fixture());
        Assert.Equal(0, help.Exit);
        Assert.Contains("--app-id <AppId>", help.Out);
        Assert.Contains("--exclude-app-id <AppId>", help.Out);
        Assert.Contains("--scope-file <file>", help.Out);
    }

    [Fact]
    public void ScopeFileTokenizer_SkipsCommentsAndKeepsQuotedPaths()
    {
        var tokens = CaptureCommand.TokenizeScopeFile(
            "# 会话中目标：每次整文件替换\r\n" +
            "--app chrome\r\n" +
            "\r\n" +
            "--exclude-app \"C:\\Program Files\\Worker\\worker.exe\" --children\r\n");

        Assert.Equal(["--app", "chrome", "--exclude-app", @"C:\Program Files\Worker\worker.exe", "--children"], tokens);
        Assert.Empty(CaptureCommand.TokenizeScopeFile("# 只有注释\n\n   "));
    }

    private static RawPacket Frame(byte[] frame, int index) =>
        new(frame, LinkType: 1, Timestamp: T0.AddMilliseconds(index * 10), SourceKind: CaptureSourceKind.Pcap);

    private static byte[] HttpGetFrame()
    {
        var http = System.Text.Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n");
        return TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], 12345, 80, http);
    }

    private static byte[] TcpFrame(byte[] srcIp, byte[] dstIp, ushort srcPort, ushort dstPort, byte[] payload)
    {
        var segment = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), dstPort);
        segment[12] = 0x50;
        segment[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(14), 65535);
        payload.CopyTo(segment, 20);
        return Ethernet(0x0800, Ipv4(6, srcIp, dstIp, segment));
    }

    private static byte[] UdpFrame(byte[] srcIp, byte[] dstIp, ushort srcPort, ushort dstPort, byte[] payload)
    {
        var datagram = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(datagram, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(4), (ushort)datagram.Length);
        payload.CopyTo(datagram, 8);
        return Ethernet(0x0800, Ipv4(17, srcIp, dstIp, datagram));
    }

    private static byte[] Ethernet(ushort etherType, byte[] payload)
    {
        var frame = new byte[14 + payload.Length];
        byte[] dst = [0x02, 0x00, 0x00, 0x00, 0x00, 0x02];
        byte[] src = [0x02, 0x00, 0x00, 0x00, 0x00, 0x01];
        dst.CopyTo(frame, 0);
        src.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), etherType);
        payload.CopyTo(frame, 14);
        return frame;
    }

    private static byte[] Ipv4(byte protocol, byte[] src, byte[] dst, byte[] payload)
    {
        var packet = new byte[20 + payload.Length];
        packet[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        packet[8] = 64;
        packet[9] = protocol;
        src.CopyTo(packet, 12);
        dst.CopyTo(packet, 16);
        payload.CopyTo(packet, 20);
        return packet;
    }

    private sealed class Fixture
    {
        public List<RunningProcessInfo> Applications { get; } = [];

        public bool CatalogAvailable { get; init; } = true;

        public string? CatalogReason { get; init; }

        public List<ConnectionOwnerEntry> Owners { get; } = [];

        public RawPacket[] Frames { get; init; } = [];
    }

    private sealed class AppCliHarness : IDisposable
    {
        public AppCliHarness()
        {
            Root = Path.Combine(Path.GetTempPath(), "netlens-app-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            DbPath = Path.Combine(Root, "netlens.db");
        }

        public string Root { get; }

        public string DbPath { get; }

        public async Task<(int Exit, string Out, string Err)> RunAsync(string[] args, Fixture fixture)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var interfaces = new FakeInterfaces();
            var catalog = new FakeCatalog(fixture.Applications, fixture.CatalogAvailable, fixture.CatalogReason);
            var owners = new FakeOwners(fixture.Owners);
            IReadOnlyList<ICaptureSourceFactory>? factories = fixture.Frames.Length > 0
                ? [new FakePcapSourceFactory(fixture.Frames)]
                : null;
            var exit = await CliRunner.RunAsync(
                args,
                output,
                error,
                autoEncoding: null,
                buildGraph: databasePath => CliComposition.Build(databasePath ?? DbPath, interfaces, catalog, owners, factories),
                environmentLanguage: null,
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
                // 临时目录清理失败可忽略（SQLite 句柄偶发延迟释放）。
            }
        }
    }

    private sealed class FakeInterfaces : INetworkInterfaceProvider
    {
        private static readonly NetworkInterfaceInfo Wifi = new(@"\Device\NPF_{WIFI}", "Intel Wi-Fi 6E AX210", "Wi-Fi adapter", IsLoopback: false, IsUp: true, Addresses: ["10.0.0.1"]);

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => [Wifi];

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [IPAddress.Parse("10.0.0.1")];

        public string? DetectPrimaryInterface() => Wifi.Id;
    }

    private sealed class FakeCatalog : IApplicationCatalog
    {
        private readonly IReadOnlyList<RunningProcessInfo> _processes;
        private readonly bool _available;
        private readonly string? _reason;

        public FakeCatalog(IReadOnlyList<RunningProcessInfo> processes, bool available, string? reason)
        {
            _processes = processes;
            _available = available;
            _reason = reason;
        }

        public bool IsAvailable(out string? reason)
        {
            reason = _reason;
            return _available;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses() => _processes;
    }

    private sealed class FakeOwners : IConnectionOwnerProvider
    {
        private readonly IReadOnlyList<ConnectionOwnerEntry> _entries;

        public FakeOwners(IReadOnlyList<ConnectionOwnerEntry> entries) => _entries = entries;

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false) => _entries;
    }

    private sealed class FakePcapSourceFactory : ICaptureSourceFactory
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FakePcapSourceFactory(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public bool Supports(CaptureOpenOptions options) => true;

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create() => new FakeSource(_frames);
    }

    private sealed class FakeSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FakeSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var frame in _frames)
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                yield return frame;
            }
        }

        public ValueTask PauseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask ResumeAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public CaptureStatisticsSnapshot GetStatistics() => new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
