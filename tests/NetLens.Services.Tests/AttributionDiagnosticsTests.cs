namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Storage;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
using NetLens.Services.Query;
using Xunit;

/// <summary>
/// 归属诊断测试（v3.57）：环境探测与建议（Npcap / ETW / 系统连接表 / 应用目录 / WinDivert 如实呈现）、
/// 活动应用过滤器的范围外/未解析/ETW 兜底计数、流归属表快照（TopFlows）、未归属率口径（实时计数 vs 会话汇总）、
/// 非应用模式/会话不存在/非法会话 ID 的行为与用例错误映射。
/// </summary>
public sealed class AttributionDiagnosticsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);
    private static readonly ConnectionOwnerEntry ChromeTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);
    private static readonly ConnectionOwnerEntry WorkerTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 15000, IPAddress.Parse("10.0.0.9"), 9000, 150);
    private static readonly ConnectionOwnerEntry NotepadTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 22222, IPAddress.Parse("10.0.0.3"), 443, 200);

    [Fact]
    public async Task StaticDiagnostics_ReflectProbeAvailability_WithActionableHints()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new FakeProbe
        {
            Npcap = false,
            NpcapReason = "未找到 wpcap.dll",
            Etw = false,
            EtwReason = "ETW 归属兜底需要管理员权限",
            ConnectionTable = true,
            Catalog = true,
        };
        var service = CreateService(new FakeApplicationsCatalog { Processes = { Chrome } }, probe: probe);
        var useCase = new GetAttributionDiagnosticsUseCase(service, new UseCaseRunner());

        var result = await useCase.ExecuteAsync(new GetAttributionDiagnosticsQuery(), ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var dto = result.Value!.Diagnostics;
        Assert.False(string.IsNullOrWhiteSpace(dto.Platform));
        Assert.Contains("x64", dto.Platform, StringComparison.OrdinalIgnoreCase);
        Assert.False(dto.WinDivertAvailable);
        Assert.False(dto.WinDivertFlowAvailable);
        Assert.False(dto.NpcapAvailable);
        Assert.False(dto.EtwAvailable);
        Assert.True(dto.ConnectionTableAvailable);
        Assert.True(dto.CatalogAvailable);
        Assert.StartsWith("未启用（", dto.FlowFilterMode, StringComparison.Ordinal);
        Assert.Equal(0, dto.FlowTableSize);
        Assert.Equal(0d, dto.UnknownRate);
        Assert.Equal(0, dto.DroppedByScope);
        Assert.Equal(0, dto.PendingOverflows);
        Assert.Equal(0, dto.DroppedUnresolved);
        Assert.Equal(0, dto.EtwFallback);
        Assert.Equal(0, dto.KeptPackets);
        Assert.False(dto.IsCapturing);
        Assert.Null(dto.SessionId);
        Assert.Empty(result.Value.TopFlows);

        // 静态诊断如实说明实现路径与降级建议：WinDivert 未启用、Npcap 缺失、ETW 不可用原因、无活动会话提示。
        Assert.Contains(dto.Hints, hint => hint.Contains("WinDivert", StringComparison.Ordinal) && hint.Contains("尚未启用", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("未检测到 Npcap", StringComparison.Ordinal) && hint.Contains("未找到 wpcap.dll", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("ETW 归属兜底不可用", StringComparison.Ordinal) && hint.Contains("管理员权限", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("静态环境诊断", StringComparison.Ordinal));
        Assert.DoesNotContain(dto.Hints, hint => hint.Contains("未归属率偏高", StringComparison.Ordinal));

        // 会话 ID 非法（≤0）由用例映射为结构化 Validation，服务层抛 NetLensException。
        var invalidQuery = await useCase.ExecuteAsync(new GetAttributionDiagnosticsQuery(0), ct);
        Assert.False(invalidQuery.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalidQuery.Error!.Kind);
        Assert.Equal("app.capture.invalid_session", invalidQuery.Error.Code);

        var thrown = await Assert.ThrowsAsync<NetLensException>(() => service.GetDiagnosticsAsync(-5, 20, ct));
        Assert.Equal("capture.app.invalid_session", thrown.Code);
    }

    [Fact]
    public async Task ActiveApplicationFilter_ReportsLiveCountsFlowOwnersAndEtwFallback()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, NotepadTcp } };
        var etw = new FakeEtw
        {
            Events =
            {
                new NetworkOwnerEvent(
                    ProtocolId.Tcp,
                    IPAddress.Parse("10.0.0.1"),
                    33333,
                    IPAddress.Parse("10.0.0.99"),
                    4444,
                    100,
                    T0),
            },
        };
        var probe = new FakeProbe { Npcap = true, Etw = true, ConnectionTable = true, Catalog = true };
        var controller = new CaptureScopeController();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var scope = new AppCaptureScope([new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Chrome.Pid, T0.UtcTicks, "pid:100")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero, etw);
        controller.Register(1, filter);

        // 判定五类帧：目标连接表 High 保留 / 范围外丢弃 ×2 / ETW 时间窗兜底保留（Inferred）/ 无法解析丢弃。
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(Frame(PcapFixture.HttpGetFrame(), 0), out var chromeOwner));
        Assert.Equal(100, chromeOwner!.Pid);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1), out _));
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 2), out _));
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 99], 33333, 4444, 1000, 0, 0x18, []), 3), out var etwOwner));
        Assert.Equal(AppAttributionSource.EtwKernelNetwork, etwOwner!.Source);
        Assert.Equal(AttributionConfidence.Inferred, etwOwner.Confidence);
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 77], 40000, 40001, 1000, 0, 0x18, []), 4), out _));

        Assert.Equal(2, filter.KeptCount);
        Assert.Equal(2, filter.DroppedScopeCount);
        Assert.Equal(1, filter.UnresolvedCount);
        Assert.Equal(1, filter.EtwFallbackCount);
        Assert.Equal(4, filter.FlowOwnerCount);

        var service = CreateService(catalog, probe: probe, activeFilters: controller, etwOwners: etw);
        var useCase = new GetAttributionDiagnosticsUseCase(service, new UseCaseRunner());

        var result = await useCase.ExecuteAsync(new GetAttributionDiagnosticsQuery(1, TopFlows: 20), ct);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var dto = result.Value!.Diagnostics;
        Assert.True(dto.NpcapAvailable);
        Assert.True(dto.EtwAvailable);
        Assert.True(dto.ConnectionTableAvailable);
        Assert.True(dto.CatalogAvailable);
        Assert.Contains("用户态后置过滤", dto.FlowFilterMode, StringComparison.Ordinal);
        Assert.Contains("ETW 时间窗 Inferred 兜底", dto.FlowFilterMode, StringComparison.Ordinal);
        Assert.Equal(1L, dto.SessionId);
        Assert.True(dto.IsCapturing);
        Assert.Equal(2, dto.KeptPackets);
        Assert.Equal(2, dto.DroppedByScope);
        Assert.Equal(1, dto.DroppedUnresolved);
        Assert.Equal(1, dto.EtwFallback);
        Assert.Equal(0, dto.PendingOverflows);
        Assert.Equal(4, dto.FlowTableSize);
        // 会话尚未落库：未归属率按实时计数回退（未解析 1 / 已判定 5 = 0.2），并提示会话不存在。
        Assert.Equal(0.2d, dto.UnknownRate, 6);
        Assert.Contains(dto.Hints, hint => hint.Contains("找不到会话 1", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("范围外丢弃 2 包", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("未解析丢弃 1 包", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("ETW 推断归属兜底 1 次", StringComparison.Ordinal));
        Assert.Contains(dto.Hints, hint => hint.Contains("未归属率偏高", StringComparison.Ordinal));

        // 流归属表快照：包含连接表 High 与 ETW Inferred 条目，更新时间不晚于当前时钟。
        var flows = result.Value.TopFlows;
        Assert.Equal(4, flows.Count);
        Assert.Contains(flows, row => row.Source == nameof(AppAttributionSource.WindowsTcpTable) && row.Confidence == nameof(AttributionConfidence.High) && row.Pid == 100 && row.InstanceKey == "pid:100");
        Assert.Contains(flows, row => row.Source == nameof(AppAttributionSource.EtwKernelNetwork) && row.Confidence == nameof(AttributionConfidence.Inferred) && row.Pid == 100);
        Assert.Contains(flows, row => row.Pid == 150);
        Assert.Contains(flows, row => row.Pid == 200);
        Assert.All(flows, row =>
        {
            Assert.StartsWith("tcp ", row.FlowKey, StringComparison.Ordinal);
            Assert.InRange(row.UpdatedAt, T0.AddSeconds(-5), T0);
        });

        // TopFlows 截断：只返回请求条数（按最近写入时间降序）。
        var limited = await useCase.ExecuteAsync(new GetAttributionDiagnosticsQuery(1, TopFlows: 2), ct);
        Assert.True(limited.IsSuccess, limited.Error?.Message);
        Assert.Equal(2, limited.Value!.TopFlows.Count);
    }

    [Fact]
    public async Task PersistedSessionAndNonAppMode_DriveModeAndUnknownRate()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new TestHost();
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome } };
        var probe = new FakeProbe { Npcap = true, Etw = true, ConnectionTable = true, Catalog = true };
        var service = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            host.Query,
            clock: new FixedClock(T0),
            activeFilters: new CaptureScopeController(),
            probe: probe);
        var useCase = new GetAttributionDiagnosticsUseCase(service, new UseCaseRunner());

        // 已结束的会话：1 个归属包（High）+ 1 个未归属包 → 未归属率取会话汇总 0.5。
        var sessionId = await host.Store.CreateSessionAsync("diag-session", CaptureMode.Application, CaptureSourceKind.Pcap, null, ct);
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var owned = new PacketOwnership(chromeId, Chrome.Name, Chrome.Pid, Chrome.Path, AppAttributionSource.WindowsTcpTable, AttributionConfidence.High);
        await host.Store.AppendPacketsAsync(
            sessionId,
            [BuildPacket(1, 60, flowId: 1, ownership: owned), BuildPacket(2, 40, flowId: 2, ownership: null)],
            ct);
        await host.Store.CompleteSessionAsync(sessionId, 2, 100, ct);

        var persisted = await useCase.ExecuteAsync(new GetAttributionDiagnosticsQuery(sessionId, TopFlows: 10), ct);
        Assert.True(persisted.IsSuccess, persisted.Error?.Message);
        var dto = persisted.Value!.Diagnostics;
        Assert.Equal(sessionId, dto.SessionId);
        Assert.False(dto.IsCapturing);
        Assert.Equal(0.5d, dto.UnknownRate, 6);
        Assert.Equal("未启用（该会话不是按应用抓包或已结束）", dto.FlowFilterMode);
        Assert.Equal(0, dto.FlowTableSize);
        Assert.Empty(persisted.Value.TopFlows);
        Assert.Contains(dto.Hints, hint => hint.Contains("未归属率偏高 50%", StringComparison.Ordinal));
        Assert.DoesNotContain(dto.Hints, hint => hint.Contains("找不到会话", StringComparison.Ordinal));

        // 非应用模式（网卡）的活动会话：明确说明未启用应用范围，流归属表为空。
        using var host2 = new TestHost();
        var controller = new CaptureScopeController();
        controller.Register(5, filter: null);
        var service2 = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            host2.Query,
            clock: new FixedClock(T0),
            activeFilters: controller,
            probe: probe);
        var useCase2 = new GetAttributionDiagnosticsUseCase(service2, new UseCaseRunner());

        var nonApp = await useCase2.ExecuteAsync(new GetAttributionDiagnosticsQuery(5), ct);
        Assert.True(nonApp.IsSuccess, nonApp.Error?.Message);
        var nonAppDto = nonApp.Value!.Diagnostics;
        Assert.True(nonAppDto.IsCapturing);
        Assert.Equal("未启用（当前会话未启用应用范围）", nonAppDto.FlowFilterMode);
        Assert.Equal(0, nonAppDto.FlowTableSize);
        Assert.Contains(nonAppDto.Hints, hint => hint.Contains("网卡模式", StringComparison.Ordinal));
    }

    private static AppCaptureService CreateService(
        FakeApplicationsCatalog catalog,
        FakeProbe probe,
        CaptureScopeController? activeFilters = null,
        FakeEtw? etwOwners = null)
    {
        var query = new TrafficQueryService(
            new InMemorySessionStore(),
            new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        return new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            activeFilters: activeFilters,
            etwOwners: etwOwners,
            probe: probe);
    }

    private static PacketRecord BuildPacket(long sequence, int length, long? flowId, PacketOwnership? ownership) =>
        new()
        {
            Sequence = sequence,
            Timestamp = T0.AddMilliseconds(sequence * 10),
            CapturedLength = length,
            OriginalLength = length,
            LinkType = 1,
            SourceKind = CaptureSourceKind.File,
            Direction = PacketDirection.Outbound,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Http1,
            Verdict = PacketVerdict.Pass,
            FlowId = flowId,
            FlowKey = new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80),
            Ownership = ownership,
        };

    private static RawPacket Frame(byte[] frame, int index) =>
        new(
            frame,
            LinkType: 1,
            Timestamp: T0.AddMilliseconds(index * 10),
            SourceKind: CaptureSourceKind.Pcap);

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;

        public long TimestampNanos => now.ToUnixTimeMilliseconds() * 1_000_000;
    }

    private sealed class FakeProbe : IAttributionEnvironmentProbe
    {
        public bool Npcap { get; set; } = true;

        public string? NpcapReason { get; set; }

        public bool Etw { get; set; } = true;

        public string? EtwReason { get; set; }

        public bool ConnectionTable { get; set; } = true;

        public string? ConnectionTableReason { get; set; }

        public bool Catalog { get; set; } = true;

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

    private sealed class FakeEtw : IEtwNetworkOwnerSource
    {
        public List<NetworkOwnerEvent> Events { get; } = [];

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public bool Start(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<NetworkOwnerEvent> DrainEvents()
        {
            if (Events.Count == 0)
            {
                return Array.Empty<NetworkOwnerEvent>();
            }

            var drained = Events.ToList();
            Events.Clear();
            return drained;
        }

        public void Stop()
        {
        }
    }
}
