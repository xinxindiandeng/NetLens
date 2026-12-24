namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Text;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Diagnostics;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Storage;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
using NetLens.Services.Diagnostics;
using NetLens.Services.Query;
using NetLens.UI;
using Xunit;

/// <summary>
/// 归属诊断视图模型测试（v3.57）：未接线守卫、刷新增填诊断与流归属表、抓包事件跟踪会话（活动/最近结束）、
/// 组件指南文本与回调、诊断包导出（成功/取消/选择器异常/写入失败）与目标条「归属诊断」命令。
/// </summary>
public sealed class AttributionDiagnosticsViewModelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly ConnectionOwnerEntry ChromeTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);

    private static readonly byte[] HttpFrame = HttpGetFrame();

    [Fact]
    public async Task UnwiredGuards_ReturnReadableStatuses_WithoutThrowing()
    {
        var ct = TestContext.Current.CancellationToken;
        var vm = new AttributionDiagnosticsViewModel();

        Assert.Null(vm.Diagnostics);
        Assert.False(vm.HasDiagnostics);
        Assert.False(vm.HasTopFlows);
        Assert.Null(vm.ActiveSessionId);
        Assert.Null(vm.LastSessionId);
        Assert.Null(vm.QuerySessionId);
        Assert.Contains("尚未刷新归属诊断", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("请先点击「刷新」", vm.ComponentGuideText, StringComparison.Ordinal);

        await vm.RefreshAsync(ct);
        Assert.StartsWith("失败：", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("未接入归属诊断用例", vm.StatusText, StringComparison.Ordinal);
        Assert.False(vm.IsRefreshing);
        Assert.Null(vm.Diagnostics);

        await vm.ExportDiagnosticsAsync(ct);
        Assert.Contains("未接入诊断服务", vm.StatusText, StringComparison.Ordinal);

        // 仅有诊断服务但无路径选择器：导出给出可读失败提示（不写文件、不抛异常）。
        var withService = new AttributionDiagnosticsViewModel(diagnosticsService: new DiagnosticsService(new RingBufferLogSink()));
        await withService.ExportDiagnosticsAsync(ct);
        Assert.Contains("未接入诊断导出路径选择器", withService.StatusText, StringComparison.Ordinal);

        // 未接入组件指南窗口：状态文本给出指引，含引导文本。
        vm.OpenComponentGuide();
        Assert.Contains("未接入组件指南窗口", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("请先点击「刷新」", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_FillsDiagnosticsAndTopFlows_TracksCaptureEvents_AndBuildsGuide()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome } };
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var probe = new FakeProbe
        {
            Npcap = false,
            NpcapReason = "未找到 wpcap.dll",
            Etw = false,
            EtwReason = "ETW 归属兜底需要管理员权限",
            ConnectionTable = true,
            Catalog = true,
        };
        var controller = new CaptureScopeController();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var scope = new AppCaptureScope([new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Chrome.Pid, T0.UtcTicks, "pid:100")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(Frame(HttpFrame, 0), out _));
        controller.Register(9, filter);

        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var appCapture = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            activeFilters: controller,
            probe: probe);
        var useCase = new GetAttributionDiagnosticsUseCase(appCapture, new UseCaseRunner());
        var bus = new TypedAppEventBus();
        var vm = new AttributionDiagnosticsViewModel(useCase, diagnosticsService: null, events: bus, topFlows: 5);
        Assert.Equal(5, vm.TopFlowsLimit);

        // 抓包开始 + 初始范围：跟踪活动会话，但在用户触发刷新前不自动扫描会话。
        await bus.PublishAsync(new CaptureStateChanged(9, Capturing: true), ct);
        await bus.PublishAsync(new CaptureScopeChanged(9, scope, T0), ct);
        Assert.Equal(9, vm.ActiveSessionId);
        Assert.Null(vm.LastSessionId);
        Assert.Equal(9, vm.QuerySessionId);
        Assert.Null(vm.Diagnostics);

        await vm.RefreshAsync(ct);

        Assert.True(vm.IsRefreshing == false);
        Assert.NotNull(vm.Diagnostics);
        Assert.True(vm.HasDiagnostics);
        var diagnostics = vm.Diagnostics!;
        Assert.False(diagnostics.NpcapAvailable);
        Assert.False(diagnostics.EtwAvailable);
        Assert.True(diagnostics.ConnectionTableAvailable);
        Assert.True(diagnostics.CatalogAvailable);
        Assert.False(diagnostics.WinDivertAvailable);
        Assert.Contains("用户态后置过滤", diagnostics.FlowFilterMode, StringComparison.Ordinal);
        Assert.Equal(1, diagnostics.FlowTableSize);
        Assert.Equal(1, diagnostics.KeptPackets);
        Assert.Equal(9L, diagnostics.SessionId);
        Assert.True(diagnostics.IsCapturing);
        Assert.Contains("诊断已刷新", vm.StatusText, StringComparison.Ordinal);

        // TopFlows 来自活动过滤器的连接归属缓存（pid:100 / 连接表 High / 时间不晚于注入时钟）。
        Assert.True(vm.HasTopFlows);
        var row = Assert.Single(vm.TopFlows);
        Assert.Equal(100, row.Pid);
        Assert.Equal("pid:100", row.InstanceKey);
        Assert.Equal(nameof(AppAttributionSource.WindowsTcpTable), row.Source);
        Assert.Equal(nameof(AttributionConfidence.High), row.Confidence);
        Assert.StartsWith("tcp ", row.FlowKey, StringComparison.Ordinal);
        Assert.InRange(row.UpdatedAt, T0.AddSeconds(-5), T0);

        // 组件指南文本：组件状态 + 建议（来自诊断快照）。
        var guide = vm.ComponentGuideText;
        Assert.Contains("Npcap：不可用", guide, StringComparison.Ordinal);
        Assert.Contains("ETW 归属兜底：不可用", guide, StringComparison.Ordinal);
        Assert.Contains("WinDivert 内核归属：未启用", guide, StringComparison.Ordinal);
        Assert.Contains("【建议】", guide, StringComparison.Ordinal);
        Assert.Contains("未检测到 Npcap", guide, StringComparison.Ordinal);
        Assert.Contains("管理员权限", guide, StringComparison.Ordinal);

        string? opened = null;
        vm.AttachComponentGuide(text => opened = text);
        vm.OpenComponentGuide();
        Assert.NotNull(opened);
        Assert.Equal(guide, opened);
        Assert.Contains("已打开归属组件指南", vm.StatusText, StringComparison.Ordinal);

        // 抓包结束：活动会话转入“最近结束”，提示刷新；刷新改查该会话（已不存在 → 回退未启用模式并提示找不到会话）。
        controller.Unregister(9);
        await bus.PublishAsync(new CaptureStateChanged(9, Capturing: false), ct);
        Assert.Null(vm.ActiveSessionId);
        Assert.Equal(9, vm.LastSessionId);
        Assert.Equal(9, vm.QuerySessionId);
        Assert.Contains("抓包已结束", vm.StatusText, StringComparison.Ordinal);

        await vm.RefreshAsync(ct);
        Assert.False(vm.Diagnostics!.IsCapturing);
        Assert.Equal("未启用（会话不存在）", vm.Diagnostics.FlowFilterMode);
        Assert.Equal(0, vm.Diagnostics.FlowTableSize);
        Assert.Empty(vm.TopFlows);
        Assert.False(vm.HasTopFlows);
        Assert.Contains(vm.Diagnostics.Hints, hint => hint.Contains("找不到会话 9", StringComparison.Ordinal));

        // 新抓包开始：清除“最近结束”，改为跟踪新活动会话。
        await bus.PublishAsync(new CaptureStateChanged(10, Capturing: true), ct);
        Assert.Equal(10, vm.ActiveSessionId);
        Assert.Null(vm.LastSessionId);
        Assert.Equal(10, vm.QuerySessionId);
    }

    [Fact]
    public async Task ExportDiagnostics_HandlesCancelPickerErrorsSuccessAndWriteFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), "netlens-diag-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var diagnosticsService = new DiagnosticsService(new RingBufferLogSink(), clock: new FixedClock(T0));
            var vm = new AttributionDiagnosticsViewModel(diagnosticsService: diagnosticsService);
            var outputPath = Path.Combine(tempRoot, "bundle.json");

            // 取消（null / 空白）：不写文件，给出可读状态。
            vm.AttachExportPathPicker(_ => Task.FromResult<string?>(null));
            await vm.ExportDiagnosticsAsync(ct);
            Assert.Contains("已取消导出诊断包", vm.StatusText, StringComparison.Ordinal);
            Assert.False(File.Exists(outputPath));

            vm.AttachExportPathPicker(_ => Task.FromResult<string?>("   "));
            await vm.ExportDiagnosticsAsync(ct);
            Assert.Contains("已取消导出诊断包", vm.StatusText, StringComparison.Ordinal);

            // 选择器异常：可读失败，不抛出。
            vm.AttachExportPathPicker(_ => Task.FromException<string?>(new InvalidOperationException("保存对话框不可用")));
            await vm.ExportDiagnosticsAsync(ct);
            Assert.StartsWith("失败：选择导出路径异常", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("保存对话框不可用", vm.StatusText, StringComparison.Ordinal);
            Assert.False(vm.IsExporting);

            // 成功：写出诊断包（JSON 格式标记），状态含路径与字节数。
            vm.AttachExportPathPicker(_ => Task.FromResult<string?>(outputPath));
            await vm.ExportDiagnosticsAsync(ct);
            Assert.Contains("诊断包已导出", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains(outputPath, vm.StatusText, StringComparison.Ordinal);
            Assert.True(File.Exists(outputPath));
            var json = await File.ReadAllTextAsync(outputPath, ct);
            Assert.Contains("\"format\": \"netlens.diagnostics/1\"", json, StringComparison.Ordinal);
            Assert.False(vm.IsExporting);

            // 写入失败（目录不存在）：导出服务返回结构化失败，视图模型给出可读失败状态。
            var missingDirPath = Path.Combine(tempRoot, "missing", "bundle.json");
            vm.AttachExportPathPicker(_ => Task.FromResult<string?>(missingDirPath));
            await vm.ExportDiagnosticsAsync(ct);
            Assert.StartsWith("失败：导出诊断包", vm.StatusText, StringComparison.Ordinal);
            Assert.False(vm.IsExporting);

            // 卸载选择器后导出：只提示未接入，不再写文件。
            vm.AttachExportPathPicker(null);
            await vm.ExportDiagnosticsAsync(ct);
            Assert.Contains("未接入诊断导出路径选择器", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }

    [Fact]
    public void TargetsBar_OpenAttributionDiagnosticsCommand_GuardsAndInvokesOpener()
    {
        var bar = new CaptureTargetsBarViewModel();

        // 未注入委托：可读失败提示，不抛异常。
        bar.OpenAttributionDiagnosticsCommand.Execute(null);
        Assert.StartsWith("失败：", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("未接入归属诊断页", bar.StatusText, StringComparison.Ordinal);

        var opened = 0;
        bar.AttachDiagnosticsOpener(() => opened++);
        bar.OpenAttributionDiagnosticsCommand.Execute(null);
        Assert.Equal(1, opened);
        Assert.Contains("已打开归属诊断页", bar.StatusText, StringComparison.Ordinal);

        // 委托异常：可读失败，不抛出。
        bar.AttachDiagnosticsOpener(() => throw new InvalidOperationException("导航不可用"));
        bar.OpenAttributionDiagnosticsCommand.Execute(null);
        Assert.Contains("打开归属诊断页异常", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("导航不可用", bar.StatusText, StringComparison.Ordinal);

        // 卸载委托后恢复守卫提示。
        bar.AttachDiagnosticsOpener(null);
        bar.OpenAttributionDiagnosticsCommand.Execute(null);
        Assert.Contains("未接入归属诊断页", bar.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Composition_WiresDiagnosticsViewModel_AndRefreshWorksWithRealGraph()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-diag-graph-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var shell = graph.Get<ShellViewModel>();
            var diagnostics = shell.AttributionDiagnostics;
            Assert.NotNull(diagnostics);
            Assert.NotNull(graph.Get<GetAttributionDiagnosticsUseCase>());
            Assert.Same(diagnostics, graph.Get<AttributionDiagnosticsViewModel>());

            // 真实组合根：无会话时静态环境诊断可成功读取（不打开抓包句柄、不展示载荷），并带 WinDivert 说明。
            await diagnostics!.RefreshAsync(ct);
            Assert.NotNull(diagnostics.Diagnostics);
            Assert.False(diagnostics.Diagnostics!.WinDivertAvailable);
            Assert.Contains(diagnostics.Diagnostics.Hints, hint => hint.Contains("WinDivert", StringComparison.Ordinal));
            Assert.StartsWith("诊断已刷新", diagnostics.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }

    private static RawPacket Frame(byte[] frame, int index) =>
        new(
            frame,
            LinkType: 1,
            Timestamp: T0.AddMilliseconds(index * 10),
            SourceKind: CaptureSourceKind.Pcap);

    private static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n");
        var tcp = new byte[20 + http.Length];
        BinaryPrimitives.WriteUInt16BigEndian(tcp, 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(2), 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.AsSpan(4), 1000);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(14), 65535);
        http.CopyTo(tcp, 20);
        return WrapIpv4(tcp, 6);
    }

    private static byte[] WrapIpv4(byte[] transport, byte protocol)
    {
        var ip = new byte[20 + transport.Length];
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip.AsSpan(2), (ushort)ip.Length);
        ip[8] = 64;
        ip[9] = protocol;
        ip[12] = 10;
        ip[15] = 1;
        ip[16] = 10;
        ip[19] = 2;
        transport.CopyTo(ip, 20);
        var eth = new byte[14 + ip.Length];
        eth[12] = 0x08;
        ip.CopyTo(eth, 14);
        return eth;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;

        public long TimestampNanos => now.ToUnixTimeMilliseconds() * 1_000_000;
    }

    private sealed class FakeProbe : IAttributionEnvironmentProbe
    {
        public bool Npcap { get; set; }

        public string? NpcapReason { get; set; }

        public bool Etw { get; set; }

        public string? EtwReason { get; set; }

        public bool ConnectionTable { get; set; }

        public string? ConnectionTableReason { get; set; }

        public bool Catalog { get; set; }

        public string? CatalogReason { get; set; }

        public bool IsNpcapAvailable(out string? reason)
        {
            reason = NpcapReason;
            return Npcap;
        }

        public bool IsEtwAvailable(out string? reason)
        {
            reason = EtwReason;
            return Etw;
        }

        public bool IsConnectionTableAvailable(out string? reason)
        {
            reason = ConnectionTableReason;
            return ConnectionTable;
        }

        public bool IsCatalogAvailable(out string? reason)
        {
            reason = CatalogReason;
            return Catalog;
        }
    }

    private sealed class FakeApplicationsCatalog : IApplicationCatalog
    {
        public List<RunningProcessInfo> Processes { get; } = [];

        public bool Available { get; set; } = true;

        public string? Reason { get; set; }

        public bool IsAvailable(out string? reason)
        {
            reason = Reason;
            return Available;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses() => [.. Processes];
    }

    private sealed class FakeOwners : IConnectionOwnerProvider
    {
        public List<ConnectionOwnerEntry> Entries { get; } = [];

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false) => [.. Entries];
    }
}
