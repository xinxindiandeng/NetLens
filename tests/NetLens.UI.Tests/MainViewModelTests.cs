namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using System.Text;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>主视图模型端到端测试（无窗口，真实临时 SQLite + 内存构造 pcap）：导入/会话/查询/详情/搜索/导出/错误路径。</summary>
public sealed class MainViewModelTests
{
    [Fact]
    public async Task ViewModel_FullWorkflow_ImportQueryDetailSearchFilterExport()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "sample.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<MainViewModel>();

            await vm.RefreshAsync(ct);
            Assert.Empty(vm.Sessions);
            Assert.Contains("共 0 个会话", vm.StatusText, StringComparison.Ordinal);

            // 导入 pcap：会话列表刷新并自动选中新会话，包列表加载第一页。
            vm.ImportPath = pcapPath;
            await vm.ImportAsync(ct);
            Assert.Single(vm.Sessions);
            Assert.Equal(1, vm.CurrentSessionId);
            Assert.NotEmpty(vm.Packets);
            Assert.Contains("导入成功", vm.StatusText, StringComparison.Ordinal);

            // 协议树详情：包含 HTTP 层与请求方法字段。
            var firstPacket = vm.Packets[0];
            await vm.InspectPacketAsync(firstPacket.Id, ct);
            Assert.Equal(firstPacket.Id, vm.CurrentPacketId);
            Assert.Contains("Ethernet", vm.DetailText, StringComparison.Ordinal);
            Assert.Contains("http.request.method", vm.DetailText, StringComparison.Ordinal);
            Assert.Contains("GET /index.html HTTP/1.1", vm.DetailText, StringComparison.Ordinal);
            Assert.Contains("分类：", vm.DetailText, StringComparison.Ordinal);
            Assert.Contains("包 #", vm.StatusText, StringComparison.Ordinal);

            // 搜索：默认载荷范围命中 GET 请求。
            vm.SearchText = "GET";
            await vm.SearchAsync(ct);
            Assert.NotEmpty(vm.SearchHits);
            Assert.Contains("命中", vm.StatusText, StringComparison.Ordinal);
            await vm.InspectPacketAsync(vm.SearchHits[0].Id, ct);
            Assert.Equal(vm.SearchHits[0].Id, vm.CurrentPacketId);

            // 显示过滤器：合法表达式生效，非法表达式转为失败状态且不抛出。
            vm.FilterExpression = "tcp.port == 80";
            await vm.ApplyFilterAsync(ct);
            Assert.NotEmpty(vm.Packets);
            Assert.Contains("tcp.port == 80", vm.StatusText, StringComparison.Ordinal);
            vm.FilterExpression = "((((";
            await vm.ApplyFilterAsync(ct);
            Assert.Contains("失败：查询包列表", vm.StatusText, StringComparison.Ordinal);

            // 清空过滤后导出 JSON。
            vm.FilterExpression = string.Empty;
            vm.Format = "json";
            var exportPath = Path.Combine(temp, "out.json");
            vm.ExportPath = exportPath;
            await vm.ExportAsync(ct);
            Assert.True(File.Exists(exportPath));
            Assert.Contains("已导出", vm.StatusText, StringComparison.Ordinal);
            var exported = File.ReadAllText(exportPath);
            Assert.Contains("netlens.packets/1", exported, StringComparison.Ordinal);
            Assert.Equal(Path.GetFullPath(exportPath), vm.ExportPath);

            // 单包载荷导出（详情坞「导出包载荷」走的主视图模型入口）：Hex 文本含 HTTP 请求行且不含链路/IP/TCP 头。
            var payloadPath = Path.Combine(temp, "p1.hex");
            Assert.True(await vm.ExportPacketPayloadAsync(firstPacket.Id, payloadPath, PayloadExportFormat.Hex, ct));
            Assert.Contains("已导出包 #", vm.StatusText, StringComparison.Ordinal);
            var payloadHex = File.ReadAllText(payloadPath);
            Assert.StartsWith("00000000  47 45 54 20 2f 69 6e 64  65 78 2e 68 74 6d 6c 20  |GET /index.html |", payloadHex, StringComparison.Ordinal);
            Assert.False(await vm.ExportPacketPayloadAsync(999, Path.Combine(temp, "missing.hex"), PayloadExportFormat.Hex, ct));
            Assert.Contains("失败：导出载荷", vm.StatusText, StringComparison.Ordinal);

            // 导入不存在文件：结构化失败，原会话仍在。
            vm.ImportPath = Path.Combine(temp, "missing.pcap");
            await vm.ImportAsync(ct);
            Assert.Contains("失败：导入", vm.StatusText, StringComparison.Ordinal);
            Assert.Single(vm.Sessions);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task ViewModel_WithoutSession_GivesActionableStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<MainViewModel>();

            vm.SearchText = "anything";
            await vm.SearchAsync(ct);
            Assert.Contains("请先选择会话", vm.StatusText, StringComparison.Ordinal);
            await vm.ExportAsync(ct);
            Assert.Contains("请先选择会话", vm.StatusText, StringComparison.Ordinal);
            await vm.ApplyFilterAsync(ct);
            Assert.Contains("请先选择会话", vm.StatusText, StringComparison.Ordinal);

            await vm.ImportAsync(ct);
            Assert.Contains("请输入要导入的文件路径", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task ViewModel_PropertiesRaisePropertyChanged_AndNormalizeFormat()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<MainViewModel>();
            var changed = new List<string?>();
            vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            vm.ImportPath = "a.pcap";
            vm.ImportPath = "a.pcap"; // 相同值不重复通知
            vm.Format = "JSON";
            vm.SearchText = "abc";
            vm.FilterExpression = "tcp";
            vm.ExportPath = "out.csv";

            Assert.Contains(nameof(MainViewModel.ImportPath), changed);
            Assert.Single(changed, name => name == nameof(MainViewModel.ImportPath));
            Assert.Contains(nameof(MainViewModel.Format), changed);
            Assert.Equal("json", vm.Format);
            Assert.Contains(nameof(MainViewModel.SearchText), changed);
            Assert.Contains(nameof(MainViewModel.FilterExpression), changed);
            Assert.Contains(nameof(MainViewModel.ExportPath), changed);
            Assert.Contains("pcapng", vm.ExportFormats);
            Assert.Contains("har", vm.ExportFormats);
            Assert.Contains("json", vm.ExportFormats);
            Assert.Contains("csv", vm.ExportFormats);
            Assert.Contains("curl", vm.ExportFormats);
            Assert.Contains("md", vm.ExportFormats);
            Assert.Contains("hex", vm.PayloadExportFormats);
            Assert.Contains("base64", vm.PayloadExportFormats);
            Assert.Contains("raw", vm.PayloadExportFormats);
            Assert.Contains("text", vm.PayloadExportFormats);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task ViewModel_PopulatesStructuredCollections_AndKeepsSelectedSession()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "structured.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<MainViewModel>();

            vm.ImportPath = pcapPath;
            await vm.ImportAsync(ct);

            var session = Assert.Single(vm.SessionItems);
            Assert.Equal(vm.CurrentSessionId, session.Id);
            Assert.NotNull(vm.SelectedSession);
            Assert.Equal(session.Id, vm.SelectedSession!.Id);
            Assert.Equal(session.Name, vm.SelectedSession.Name);

            var packet = Assert.Single(vm.PacketRows);
            Assert.Equal(1, packet.Sequence);
            Assert.Equal("10.0.0.1", TrafficAnalysis.ParseFlow(packet.Flow).SrcIp);
            Assert.Equal("80", TrafficAnalysis.ParseFlow(packet.Flow).DstPort);

            await vm.RefreshAsync(ct);
            Assert.NotNull(vm.SelectedSession);
            Assert.Equal(session.Id, vm.SelectedSession!.Id);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task ViewModel_LoadPacketHex_ReturnsDumpableBytesAndHandlesMissingPacket()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "hex.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<MainViewModel>();
            vm.ImportPath = pcapPath;
            await vm.ImportAsync(ct);

            var packetId = vm.Packets[0].Id;
            var hex = await vm.LoadPacketHexAsync(packetId, 4096, ct: ct);
            Assert.NotNull(hex);
            Assert.Equal(packetId, hex!.PacketId);
            Assert.Equal(1, hex.Sequence);
            Assert.True(hex.TotalBytes > 0);
            Assert.False(hex.Truncated);
            Assert.Contains("45 00", hex.Hex, StringComparison.Ordinal);

            var small = await vm.LoadPacketHexAsync(packetId, 4, ct: ct);
            Assert.NotNull(small);
            Assert.True(small!.Truncated);

            var missing = await vm.LoadPacketHexAsync(999_999, 4096, ct: ct);
            Assert.Null(missing);
            Assert.Contains("失败：读取包字节", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task AsyncCommand_DisablesWhileRunning_AndPreventsDoubleExecution()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;
        var command = new AsyncCommand(async () =>
        {
            runs++;
            await gate.Task;
        });

        Assert.True(command.CanExecute(null));
        var first = command.ExecuteAsync();
        Assert.False(command.CanExecute(null));
        Assert.True(command.IsRunning);
        await command.ExecuteAsync(); // 执行中再次调用直接忽略
        Assert.Equal(1, runs);

        gate.SetResult();
        await first;
        Assert.True(command.CanExecute(null));
        Assert.False(command.IsRunning);
    }

    [Fact]
    public void AppComposition_ParsesDbArgument_InAllForms()
    {
        Assert.Equal("x.db", AppComposition.ParseDatabaseArgument(["--db", "x.db"]));
        Assert.Equal("y.db", AppComposition.ParseDatabaseArgument(["--db=y.db"]));
        Assert.Null(AppComposition.ParseDatabaseArgument(["--other", "z"]));
        Assert.Null(AppComposition.ParseDatabaseArgument(["--db"]));
        var resolved = AppComposition.ResolveDatabasePath("rel.db");
        Assert.Equal(Path.GetFullPath("rel.db"), resolved);
        Assert.Contains("NetLens", AppComposition.DefaultDatabasePath(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Composition_ResolvesDesktopUseCases_WithInjectedLog()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var log = new RecordingLogSink();
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"), log: log);
            Assert.NotNull(graph.Get<ListSessionsUseCase>());
            Assert.NotNull(graph.Get<ImportCaptureFileUseCase>());
            Assert.NotNull(graph.Get<SearchTrafficUseCase>());
            Assert.NotNull(graph.Get<ExportSessionUseCase>());
            Assert.IsType<MainViewModel>(graph.Get<MainViewModel>());
            var vm = graph.Get<MainViewModel>();
            await vm.RefreshAsync(ct);
            Assert.Contains("共 0 个会话", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task SessionModeFilter_SplitsCaptureAndProxySessions()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var store = graph.Get<ISessionStore>();
            await store.CreateSessionAsync("抓包会话", NetLens.Kernel.Models.CaptureMode.FileImport, NetLens.Kernel.Models.CaptureSourceKind.File, "a.pcap", ct);
            await store.CreateSessionAsync("代理会话", NetLens.Kernel.Models.CaptureMode.Proxy, NetLens.Kernel.Models.CaptureSourceKind.Proxy, null, ct);

            var vm = graph.Get<MainViewModel>();
            await vm.RefreshAsync(ct);
            Assert.Equal(2, vm.SessionItems.Count);
            Assert.Equal((2, 1, 1), vm.SessionModeCounts);

            vm.SessionModeFilter = "proxy";
            Assert.Equal("代理会话", Assert.Single(vm.SessionItems).Name);

            vm.SessionModeFilter = "capture";
            Assert.Equal("抓包会话", Assert.Single(vm.SessionItems).Name);

            vm.SessionModeFilter = "all";
            Assert.Equal(2, vm.SessionItems.Count);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netlens-ui-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论（SQLite 连接可能延迟释放）。
        }
    }

    private static byte[] BuildPcap(byte[] frame)
    {
        var bytes = new byte[24 + 16 + frame.Length];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0xA1B2C3D4u);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], 4);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 262144);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], 1_700_000_000);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[32..], (uint)frame.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..], (uint)frame.Length);
        frame.CopyTo(span[40..]);
        return bytes;
    }

    private static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\nUser-Agent: netlens-ui-test\r\n\r\n");
        var tcp = new byte[20 + http.Length];
        BinaryPrimitives.WriteUInt16BigEndian(tcp, 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(2), 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.AsSpan(4), 1000);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(14), 65535);
        http.CopyTo(tcp, 20);

        var ip = new byte[20 + tcp.Length];
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip.AsSpan(2), (ushort)ip.Length);
        ip[8] = 64;
        ip[9] = 6;
        new byte[] { 10, 0, 0, 1 }.CopyTo(ip, 12);
        new byte[] { 10, 0, 0, 2 }.CopyTo(ip, 16);
        tcp.CopyTo(ip, 20);

        var frame = new byte[14 + ip.Length];
        new byte[] { 0x02, 0, 0, 0, 0, 2 }.CopyTo(frame, 0);
        new byte[] { 0x02, 0, 0, 0, 0, 1 }.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), 0x0800);
        ip.CopyTo(frame, 14);
        return frame;
    }

    private sealed class RecordingLogSink : ILogSink
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries => _entries;

        public LogLevel MinLevel => LogLevel.Debug;

        public void Write(in LogEntry entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public void Flush()
        {
        }
    }
}
