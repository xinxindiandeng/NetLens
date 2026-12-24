namespace NetLens.Services.Tests;

using System.Net;
using System.Runtime.CompilerServices;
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
/// 应用抓包编排服务测试：应用候选聚合/系统过滤/搜索、结构化选择解析（选择器 + AppId + 排除项 + 冲突）、
/// 基于落库包归属的会话汇总（内存库与 SQLite 持久化）、排除优先过滤语义，以及对应应用层用例与 DTO 映射。
/// </summary>
public sealed class AppCaptureServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo ChromeSecond = new(101, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo ChromeOtherPath = new(102, "chrome.exe", @"D:\Portable\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly RunningProcessInfo Helper = new(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);
    private static readonly NetworkInterfaceInfo Wifi = new("id-eth", "Ethernet", "Intel", IsLoopback: false, IsUp: true, Addresses: ["10.0.0.1"]);

    private static readonly ConnectionOwnerEntry ChromeTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);
    private static readonly ConnectionOwnerEntry ChromeUdp = new(
        ProtocolId.Udp, IPAddress.Parse("10.0.0.1"), 53000, IPAddress.Any, 0, 100);
    private static readonly ConnectionOwnerEntry WorkerTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 15000, IPAddress.Parse("10.0.0.9"), 9000, 150);
    private static readonly ConnectionOwnerEntry HelperTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 16000, IPAddress.Parse("10.0.0.10"), 9000, 160);
    private static readonly ConnectionOwnerEntry NotepadTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 22222, IPAddress.Parse("10.0.0.3"), 443, 200);

    [Fact]
    public void ListApps_GroupsInstances_FiltersSystemAndSearches()
    {
        var protectedProcess = new RunningProcessInfo(300, "System", null, T0, 0);
        var catalog = new FakeApplicationsCatalog
        {
            Processes = { Chrome, Notepad, ChromeSecond, Worker, ChromeOtherPath, Helper, protectedProcess },
        };
        var service = CreateService(catalog, out _);

        var listing = service.ListApps();

        Assert.True(listing.Available);
        Assert.Null(listing.UnavailableReason);
        // 默认过滤系统目录（notepad）与路径不可读的受保护进程；按应用名 → 路径 → AppId 排序。
        Assert.Equal(["chrome", "chrome", "helper", "worker"], listing.Applications.Select(candidate => candidate.Name));
        var firstChrome = listing.Applications[0];
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), firstChrome.AppId);
        Assert.Equal(2, firstChrome.InstanceCount);
        Assert.Equal([100, 101], firstChrome.Instances.Select(instance => instance.Pid));
        Assert.Equal(Chrome.Path, firstChrome.Path);
        Assert.Equal(AppIdentityFactory.Create(ChromeOtherPath.Name, ChromeOtherPath.Path), listing.Applications[1].AppId);

        var withSystem = service.ListApps(new AppCatalogQuery(IncludeSystem: true));
        Assert.True(withSystem.Available);
        Assert.Contains(withSystem.Applications, candidate => candidate.Name == "notepad");
        Assert.Contains(withSystem.Applications, candidate => candidate.Name == "system");

        var byName = service.ListApps(new AppCatalogQuery(Search: "HELPER"));
        Assert.Equal(["helper"], byName.Applications.Select(candidate => candidate.Name));

        var byPath = service.ListApps(new AppCatalogQuery(Search: @"apps\worker"));
        Assert.Equal(["worker"], byPath.Applications.Select(candidate => candidate.Name));

        var byAppId = service.ListApps(new AppCatalogQuery(Search: firstChrome.AppId));
        Assert.Equal(firstChrome.AppId, Assert.Single(byAppId.Applications).AppId);

        var none = service.ListApps(new AppCatalogQuery(Search: "no-such-app"));
        Assert.Empty(none.Applications);
        Assert.True(none.Available);
    }

    [Fact]
    public void ListApps_CarriesPublisherWindowElevation_AndFiltersOnlyWithWindow()
    {
        var elevatedChrome = Chrome with { HasWindow = true, IsElevated = true, Publisher = "Google LLC" };
        var secondChrome = ChromeSecond with { Publisher = "Google LLC" };
        var windowedHelper = Helper with { HasWindow = true };
        var catalog = new FakeApplicationsCatalog { Processes = { elevatedChrome, secondChrome, Worker, windowedHelper, Notepad } };
        var service = CreateService(catalog, out _);

        var listing = service.ListApps();

        // 多开合并：任一实例有窗口 / 提升即为真；发布者取首个非空值。
        var chrome = listing.Applications.Single(candidate => candidate.Name == "chrome");
        Assert.True(chrome.HasWindow);
        Assert.True(chrome.IsElevated);
        Assert.Equal("Google LLC", chrome.Publisher);
        Assert.Equal(2, chrome.InstanceCount);
        var worker = listing.Applications.Single(candidate => candidate.Name == "worker");
        Assert.False(worker.HasWindow);
        Assert.False(worker.IsElevated);
        Assert.Null(worker.Publisher);
        var helper = listing.Applications.Single(candidate => candidate.Name == "helper");
        Assert.True(helper.HasWindow);
        Assert.False(helper.IsElevated);
        Assert.Null(helper.Publisher);

        // 仅保留有可见顶层窗口的应用（系统目录应用仍按 IncludeSystem 默认过滤）。
        var windowOnly = service.ListApps(new AppCatalogQuery(OnlyWithWindow: true));
        Assert.Equal(["chrome", "helper"], windowOnly.Applications.Select(candidate => candidate.Name));

        // 搜索与窗口过滤可叠加；无窗口应用被窗口过滤排除。
        var combined = service.ListApps(new AppCatalogQuery(Search: "chrome", OnlyWithWindow: true));
        Assert.Equal("chrome", Assert.Single(combined.Applications).Name);
        var excluded = service.ListApps(new AppCatalogQuery(Search: "worker", OnlyWithWindow: true));
        Assert.Empty(excluded.Applications);
        Assert.True(excluded.Available);
    }

    [Fact]
    public async Task ListCapturableApps_PropagatesWindowFilterAndFieldsToDto()
    {
        var ct = TestContext.Current.CancellationToken;
        var elevatedChrome = Chrome with { HasWindow = true, IsElevated = true, Publisher = "Google LLC" };
        var secondChrome = ChromeSecond with { Publisher = "Google LLC" };
        var catalog = new FakeApplicationsCatalog { Processes = { elevatedChrome, secondChrome, Worker } };
        var service = CreateService(catalog, out _);
        var useCase = new ListCapturableAppsUseCase(service, new UseCaseRunner());

        var all = await useCase.ExecuteAsync(null, ct);
        Assert.True(all.IsSuccess, all.Error?.Message);
        var chrome = all.Value!.Items.Single(item => item.Name == "chrome");
        Assert.Equal("Google LLC", chrome.Publisher);
        Assert.True(chrome.HasWindow);
        Assert.True(chrome.IsElevated);
        Assert.Equal(2, chrome.Instances.Count);
        Assert.True(chrome.Instances[0].HasWindow);
        Assert.False(chrome.Instances[1].HasWindow);
        Assert.True(chrome.Instances[0].IsElevated);
        Assert.False(chrome.Instances[1].IsElevated);
        Assert.Equal([Chrome.Path, ChromeSecond.Path], chrome.Instances.Select(instance => instance.Path));

        var filtered = await useCase.ExecuteAsync(new ListCapturableAppsQuery(OnlyWithWindow: true), ct);
        Assert.True(filtered.IsSuccess, filtered.Error?.Message);
        Assert.Equal("chrome", Assert.Single(filtered.Value!.Items).Name);
    }

    [Fact]
    public void ListApps_ReportsCatalogUnavailable()
    {
        var catalog = new FakeApplicationsCatalog { Available = false, Reason = "仅支持 Windows" };
        var service = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry())),
            log: new CapturingLogSink());

        var listing = service.ListApps();

        Assert.False(listing.Available);
        Assert.Equal("仅支持 Windows", listing.UnavailableReason);
        Assert.Empty(listing.Applications);
    }

    [Fact]
    public void BuildScope_MergesSelectorsExcludesAndLogsScopeEstablished()
    {
        var helper = new RunningProcessInfo(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Notepad, Worker, helper } };
        var log = new CapturingLogSink();
        var service = CreateService(catalog, out _, log);

        var result = service.BuildScope(new AppCaptureSelection(
            Selectors: ["chrome"],
            ExcludeSelectors: ["pid:150"],
            IncludeChildren: true));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var scope = result.Value!;
        Assert.True(scope.IncludeChildren);
        Assert.True(scope.HasExcludes);
        var target = Assert.Single(scope.Targets);
        Assert.False(target.IsPinned);
        Assert.Equal("chrome", target.Name);
        Assert.Equal(AppIdentityFactory.CreateForName("chrome"), target.AppId);
        var exclude = Assert.Single(scope.Excludes!);
        Assert.True(exclude.IsPinned);
        Assert.Equal(150, exclude.Pid);
        Assert.Equal("pid:150", exclude.Label);

        var entry = Assert.Single(log.Entries, item => item.EventId == LogEvents.AttributionScopeEstablished);
        Assert.Contains("目标 1 个", entry.Message);
        Assert.Contains("排除 1 个", entry.Message);
    }

    [Fact]
    public void BuildScope_ResolvesAppIdsByApplicationIdentity()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Notepad, Worker } };
        var service = CreateService(catalog, out _);
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);

        var result = service.BuildScope(new AppCaptureSelection(AppIds: [chromeId]));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var target = Assert.Single(result.Value!.Targets);
        Assert.Equal(chromeId, target.AppId);
        Assert.Equal(@"c:\program files\google\chrome\application\chrome.exe", target.Path);
        Assert.Equal("chrome", target.Label);
        Assert.Null(target.Pid);
        Assert.False(result.Value.HasExcludes);

        var conflict = service.BuildScope(new AppCaptureSelection(AppIds: [chromeId], ExcludeAppIds: [chromeId]));
        Assert.False(conflict.IsSuccess);
        Assert.Equal("capture.app.exclude_conflict", conflict.Error!.Code);
        Assert.Equal(ErrorKind.Validation, conflict.Error.Kind);

        var bySelectorConflict = service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"], ExcludeSelectors: ["CHROME"]));
        Assert.False(bySelectorConflict.IsSuccess);
        Assert.Equal("capture.app.exclude_conflict", bySelectorConflict.Error!.Code);
    }

    [Fact]
    public void BuildScope_RejectsEmptyInvalidUnknownOrUnavailableSelections()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Notepad, Worker } };
        var service = CreateService(catalog, out _);

        Assert.Equal("capture.app.no_target", service.BuildScope(null).Error!.Code);
        Assert.Equal("capture.app.no_target", service.BuildScope(new AppCaptureSelection()).Error!.Code);
        Assert.Equal("capture.app.invalid_selector", service.BuildScope(new AppCaptureSelection(AppIds: ["  "])).Error!.Code);
        Assert.Equal("capture.app.invalid_selector", service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"], ExcludeAppIds: [""])).Error!.Code);
        Assert.Equal("capture.app.invalid_selector", service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"], ExcludeSelectors: ["  "])).Error!.Code);
        Assert.Equal("capture.app.not_found", service.BuildScope(new AppCaptureSelection(AppIds: ["win:name:missing"])).Error!.Code);
        Assert.Equal("capture.app.not_found", service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"], ExcludeAppIds: ["win:name:missing"])).Error!.Code);
        Assert.Equal("capture.app.not_found", service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"], ExcludeSelectors: ["pid:999"])).Error!.Code);

        catalog.Available = false;
        catalog.Reason = "仅支持 Windows";
        var unavailable = service.BuildScope(new AppCaptureSelection(Selectors: ["chrome"]));
        Assert.False(unavailable.IsSuccess);
        Assert.Equal("capture.app.catalog_unavailable", unavailable.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error.Kind);

        var unavailableAppId = service.BuildScope(new AppCaptureSelection(AppIds: ["win:name:chrome"]));
        Assert.Equal("capture.app.catalog_unavailable", unavailableAppId.Error!.Code);
    }

    [Fact]
    public async Task SummarizeAsync_AggregatesOwnershipStatsAndInstances()
    {
        using var host = new TestHost();
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Notepad } };
        var service = new AppCaptureService(new ApplicationCatalogService(catalog), host.Query, log: new CapturingLogSink());
        var sessionId = await host.Store.CreateSessionAsync("summary", CaptureMode.Application, CaptureSourceKind.Pcap, null, CancellationToken.None);
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var notepadId = AppIdentityFactory.Create(Notepad.Name, Notepad.Path);
        var chromeOwner = new PacketOwnership(chromeId, "chrome.exe", 100, Chrome.Path, AppAttributionSource.WindowsTcpTable, AttributionConfidence.Exact);
        var chromeHigh = chromeOwner with { Pid = 101, Confidence = AttributionConfidence.High };
        var notepadOwner = new PacketOwnership(notepadId, "notepad.exe", 200, Notepad.Path, AppAttributionSource.EtwKernelNetwork, AttributionConfidence.Inferred);
        await host.Store.AppendPacketsAsync(
            sessionId,
            [
                BuildPacket(1, 100, flowId: 1, chromeOwner),
                BuildPacket(2, 60, flowId: 1, chromeOwner),
                BuildPacket(3, 40, flowId: 2, chromeHigh),
                BuildPacket(4, 30, flowId: 3, notepadOwner),
                BuildPacket(5, 10, flowId: null, ownership: null),
            ],
            CancellationToken.None);

        var summary = await service.SummarizeAsync(sessionId, includeInstances: true, CancellationToken.None);

        Assert.Equal(sessionId, summary.SessionId);
        Assert.Empty(summary.Warnings);
        Assert.Equal(5, summary.Stats.PacketCount);
        Assert.Equal(4, summary.Stats.AttributedPackets);
        Assert.Equal(1, summary.Stats.UnattributedPackets);
        Assert.Equal(3, summary.Stats.HighConfidencePackets);
        Assert.Equal(1, summary.Stats.InferredConfidencePackets);
        Assert.Equal(0.2d, summary.Stats.UnattributedRatio, 6);

        Assert.Equal(2, summary.Apps.Count);
        var chrome = summary.Apps[0];
        Assert.Equal(chromeId, chrome.AppId);
        Assert.Equal("chrome.exe", chrome.Name);
        Assert.Equal(Chrome.Path, chrome.Path);
        Assert.Equal([100, 101], chrome.Pids);
        Assert.Equal(3, chrome.PacketCount);
        Assert.Equal(200, chrome.ByteCount);
        Assert.Equal(2, chrome.FlowCount);
        Assert.Equal(3, chrome.HighConfidencePackets);
        Assert.Equal(0, chrome.InferredConfidencePackets);
        Assert.Equal(
            [new AppCaptureInstanceSummary(100, 2, 160), new AppCaptureInstanceSummary(101, 1, 40)],
            chrome.Instances);

        var notepad = summary.Apps[1];
        Assert.Equal(notepadId, notepad.AppId);
        Assert.Equal(1, notepad.PacketCount);
        Assert.Equal(30, notepad.ByteCount);
        Assert.Equal(1, notepad.FlowCount);
        Assert.Equal(0, notepad.HighConfidencePackets);
        Assert.Equal(1, notepad.InferredConfidencePackets);
        Assert.Equal([new AppCaptureInstanceSummary(200, 1, 30)], notepad.Instances);

        var withoutInstances = await service.SummarizeAsync(sessionId, includeInstances: false, CancellationToken.None);
        Assert.All(withoutInstances.Apps, app => Assert.Empty(app.Instances));
    }

    [Fact]
    public async Task SummarizeAsync_EmitsWarningsForEmptyOrUnattributedSessions_AndValidatesSession()
    {
        using var host = new TestHost();
        var service = new AppCaptureService(new ApplicationCatalogService(new FakeApplicationsCatalog()), host.Query);

        var emptySession = await host.Store.CreateSessionAsync("empty", CaptureMode.Application, CaptureSourceKind.Pcap, null, CancellationToken.None);
        var empty = await service.SummarizeAsync(emptySession, includeInstances: false, CancellationToken.None);
        Assert.Empty(empty.Apps);
        Assert.Equal(0d, empty.Stats.UnattributedRatio);
        Assert.Contains(empty.Warnings, warning => warning.Contains("没有包", StringComparison.Ordinal));

        var plainSession = await host.Store.CreateSessionAsync("plain", CaptureMode.Interface, CaptureSourceKind.Pcap, null, CancellationToken.None);
        await host.Store.AppendPacketsAsync(plainSession, [BuildPacket(1, 20, flowId: 1, ownership: null)], CancellationToken.None);
        var plain = await service.SummarizeAsync(plainSession, includeInstances: false, CancellationToken.None);
        Assert.Empty(plain.Apps);
        Assert.Equal(1, plain.Stats.UnattributedPackets);
        Assert.Equal(1d, plain.Stats.UnattributedRatio, 6);
        Assert.Contains(plain.Warnings, warning => warning.Contains("没有归属数据", StringComparison.Ordinal));

        var invalid = await Assert.ThrowsAsync<NetLensException>(() => service.SummarizeAsync(0, false, CancellationToken.None));
        Assert.Equal("capture.app.invalid_session", invalid.Code);
        Assert.Equal(ErrorKind.Validation, invalid.Error.Kind);

        var missing = await Assert.ThrowsAsync<NetLensException>(() => service.SummarizeAsync(9999, false, CancellationToken.None));
        Assert.Equal("capture.app.session_not_found", missing.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);
    }

    [Fact]
    public async Task SummarizeAsync_ReadsSqlitePersistedOwnershipAfterReopen()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "netlens-app-tests", Guid.NewGuid().ToString("N"), "netlens.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        try
        {
            var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Notepad } };
            var owners = new FakeOwners { Entries = { ChromeTcp, ChromeUdp, NotepadTcp } };
            var frames = new[]
            {
                Frame(PcapFixture.HttpGetFrame(), 0),
                Frame(PcapFixture.UdpFrame([10, 0, 0, 1], [8, 8, 8, 8], 53000, 53, [1, 2, 3, 4]), 1),
                Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 2),
            };
            long sessionId;
            var expectedBytes = frames[0].CapturedLength + frames[1].CapturedLength;
            using (var host = new TestHost(
                extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)),
                databasePath: dbPath,
                applications: catalog,
                connectionOwners: owners))
            {
                var catalogService = new ApplicationCatalogService(catalog);
                var appCapture = new AppCaptureService(catalogService, host.Query);
                var useCase = new StartCaptureUseCase(
                    host.Capture,
                    host.Sessions,
                    new NetworkInterfaceService(new FakeInterfaces()),
                    host.Runner,
                    catalogService,
                    proxy: null,
                    appCapture: appCapture);
                var captured = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]), null, CancellationToken.None);
                Assert.True(captured.IsSuccess, captured.Error?.Message);
                sessionId = captured.Value!.SessionId;
                Assert.Equal(2, captured.Value.PacketCount);

                var capturedSummary = await appCapture.SummarizeAsync(sessionId, includeInstances: true, CancellationToken.None);
                var capturedChrome = Assert.Single(capturedSummary.Apps);
                Assert.Equal(2, capturedChrome.PacketCount);
                Assert.Equal(expectedBytes, capturedChrome.ByteCount);
                Assert.Equal(2, capturedChrome.FlowCount);
                Assert.Equal(2, capturedChrome.HighConfidencePackets);
                Assert.Equal([new AppCaptureInstanceSummary(100, 2, expectedBytes)], capturedChrome.Instances);
            }

            // 重新打开 SQLite 库：归属列应已随包落盘并可经查询读回。
            using (var reopened = new TestHost(databasePath: dbPath))
            {
                var persisted = new List<PacketRecord>();
                await foreach (var packet in reopened.Query.EnumerateSessionAsync(sessionId, CancellationToken.None))
                {
                    persisted.Add(packet);
                }

                Assert.Equal(2, persisted.Count);
                Assert.All(persisted, packet => Assert.NotNull(packet.Ownership));
                Assert.Equal("chrome.exe", persisted[0].Ownership!.ProcessName);
                Assert.Equal(100, persisted[0].Ownership!.Pid);
                Assert.Equal(AppAttributionSource.WindowsTcpTable, persisted[0].Ownership!.Source);
                Assert.Equal(AttributionConfidence.High, persisted[0].Ownership!.Confidence);
                Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), persisted[0].Ownership!.AppId);

                var catalogService = new ApplicationCatalogService(new FakeApplicationsCatalog { Processes = { Chrome } });
                var service = new AppCaptureService(catalogService, reopened.Query);
                var summary = await service.SummarizeAsync(sessionId, includeInstances: true, CancellationToken.None);
                var chrome = Assert.Single(summary.Apps);
                Assert.Equal(2, chrome.PacketCount);
                Assert.Equal(expectedBytes, chrome.ByteCount);
                Assert.Equal(2, chrome.FlowCount);
                Assert.Equal(0, summary.Stats.UnattributedPackets);
                Assert.Equal([new AppCaptureInstanceSummary(100, 2, expectedBytes)], chrome.Instances);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(dbPath)!, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论（SQLite 连接可能延迟释放）。
            }
        }
    }

    [Fact]
    public async Task AppScopeFilter_ExcludesProcessesAndDoesNotTraverseExcludedSubtree()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var scope = new AppCaptureScope(
            [new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")],
            IncludeChildren: true,
            Excludes: [new AppCaptureTarget(AppIdentityFactory.CreateForName("worker"), Name: "worker")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);

        var chromeFrame = Frame(PcapFixture.HttpGetFrame(), 0);
        var workerFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1);
        var helperFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 10], 16000, 9000, 1000, 0, 0x18, []), 2);

        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(chromeFrame, out var chromeOwner));
        Assert.Equal(100, chromeOwner!.Pid);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(workerFrame, out _));
        // helper 是 worker 的子进程：子进程树展开不穿过被排除的父进程，因此也不在范围内。
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(helperFrame, out _));
        Assert.Equal([100], filter.TargetPids);
    }

    [Fact]
    public void AppScopeFilter_ExcludesIdentityAndPinnedTargets()
    {
        var otherChrome = new RunningProcessInfo(120, "chrome.exe", @"D:\Portable\chrome.exe", T0, 1);
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, otherChrome, Worker } };
        var owners = new FakeOwners
        {
            Entries =
            {
                ChromeTcp,
                WorkerTcp,
                new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12000, IPAddress.Parse("10.0.0.12"), 443, 120),
            },
        };
        var scope = new AppCaptureScope(
            [new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")],
            Excludes:
            [
                new AppCaptureTarget(
                    AppIdentityFactory.Create(Chrome.Name, Chrome.Path),
                    Name: Chrome.Name,
                    Path: AppIdentityFactory.TryNormalizePath(Chrome.Path),
                    Pid: 100,
                    StartTimeUtcTicks: T0.UtcTicks),
            ]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);

        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(Frame(PcapFixture.HttpGetFrame(), 0), out _));
        // 排除项是固定实例：同应用另一路径的实例仍在目标集合中（此处仅 120 保留，100 被排除）。
        Assert.Equal([120], filter.TargetPids);
        var other = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 12], 12000, 443, 1000, 0, 0x18, []), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(other, out var owner));
        Assert.Equal(120, owner!.Pid);
        Assert.Equal([120], filter.TargetPids);
    }

    [Fact]
    public async Task StartCaptureUseCase_WithAppCapture_AppliesExcludesAndReportsSelectionErrors()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var frames = new[]
        {
            Frame(PcapFixture.HttpGetFrame(), 0),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 10], 16000, 9000, 1000, 0, 0x18, []), 2),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 3),
        };
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)),
            applications: catalog,
            connectionOwners: owners);
        var catalogService = new ApplicationCatalogService(catalog);
        var appCapture = new AppCaptureService(catalogService, host.Query);
        var useCase = new StartCaptureUseCase(
            host.Capture,
            host.Sessions,
            new NetworkInterfaceService(new FakeInterfaces()),
            host.Runner,
            catalogService,
            proxy: null,
            appCapture: appCapture);
        var observed = new List<PacketRecord>();

        var result = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(
                Interface: "1",
                Apps: ["chrome"],
                ExcludeApps: ["worker"],
                IncludeChildren: true),
            record => observed.Add(record),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Message);
        // chrome 保留，worker 被排除，helper 为 worker 子进程（不穿过被排除进程），notepad 非目标。
        var only = Assert.Single(observed);
        Assert.Equal(100, only.Ownership!.Pid);
        Assert.Equal(1, result.Value!.PacketCount);

        var excludedWithoutApp = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(Interface: "1", ExcludeApps: ["worker"]),
            null,
            CancellationToken.None);
        Assert.False(excludedWithoutApp.IsSuccess);
        Assert.Equal("app.capture.exclude_requires_app", excludedWithoutApp.Error!.Code);
        Assert.Equal(ErrorKind.Validation, excludedWithoutApp.Error.Kind);

        var conflict = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"], ExcludeApps: ["chrome"]),
            null,
            CancellationToken.None);
        Assert.False(conflict.IsSuccess);
        Assert.Equal("capture.app.exclude_conflict", conflict.Error!.Code);
    }

    [Fact]
    public async Task AppCaptureUseCases_MapCandidatesSummaryAndErrors()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Notepad, Worker } };
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource([Frame(PcapFixture.HttpGetFrame(), 0)])),
            applications: catalog,
            connectionOwners: owners);
        var catalogService = new ApplicationCatalogService(catalog);
        var appCapture = new AppCaptureService(catalogService, host.Query);
        var runner = new UseCaseRunner();
        var list = new ListCapturableAppsUseCase(appCapture, runner);

        var candidates = await list.ExecuteAsync(new ListCapturableAppsQuery(Search: "chrome"), CancellationToken.None);
        Assert.True(candidates.IsSuccess);
        var candidateList = candidates.Value!;
        Assert.True(candidateList.Available);
        var candidate = Assert.Single(candidateList.Items);
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), candidate.AppId);
        Assert.Equal(2, candidate.Instances.Count);
        Assert.Equal([100, 101], candidate.Instances.Select(instance => instance.Pid));
        Assert.Equal(Chrome.Path, candidate.Instances[0].Path);

        catalog.Available = false;
        catalog.Reason = "no catalog";
        var unavailable = await list.ExecuteAsync(null, CancellationToken.None);
        Assert.True(unavailable.IsSuccess);
        Assert.False(unavailable.Value!.Available);
        Assert.Equal("no catalog", unavailable.Value.UnavailableReason);
        Assert.Empty(unavailable.Value.Items);

        catalog.Available = true;
        var start = new StartCaptureUseCase(
            host.Capture,
            host.Sessions,
            new NetworkInterfaceService(new FakeInterfaces()),
            runner,
            catalogService,
            proxy: null,
            appCapture: appCapture);
        var started = await start.ExecuteAsync(new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]), null, CancellationToken.None);
        Assert.True(started.IsSuccess, started.Error?.Message);

        var summaryUseCase = new GetAppCaptureSummaryUseCase(appCapture, runner);
        var summary = await summaryUseCase.ExecuteAsync(new GetAppCaptureSummaryQuery(started.Value!.SessionId), CancellationToken.None);
        Assert.True(summary.IsSuccess, summary.Error?.Message);
        var dto = summary.Value!;
        Assert.Equal(started.Value.SessionId, dto.SessionId);
        var app = Assert.Single(dto.Apps);
        Assert.Equal("chrome.exe", app.Name);
        Assert.Equal(1, app.PacketCount);
        Assert.Equal(1, app.FlowCount);
        Assert.Empty(app.Instances);
        Assert.Equal(1, dto.Stats.AttributedPackets);
        Assert.Equal(0d, dto.Stats.UnattributedRatio, 6);
        Assert.Empty(dto.Warnings);

        var invalid = await summaryUseCase.ExecuteAsync(new GetAppCaptureSummaryQuery(0), CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("app.capture.invalid_session", invalid.Error!.Code);
        Assert.Equal(ErrorKind.Validation, invalid.Error.Kind);

        var nullQuery = await summaryUseCase.ExecuteAsync(null, CancellationToken.None);
        Assert.False(nullQuery.IsSuccess);
        Assert.Equal("app.capture.invalid_session", nullQuery.Error!.Code);

        var missing = await summaryUseCase.ExecuteAsync(new GetAppCaptureSummaryQuery(9999), CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal("capture.app.session_not_found", missing.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);
    }

    [Fact]
    public async Task StartCapture_AcceptsPickerAppIdsAndExcludeAppIds()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var frames = new[]
        {
            Frame(PcapFixture.HttpGetFrame(), 0),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 2),
        };
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)),
            applications: catalog,
            connectionOwners: owners);
        var catalogService = new ApplicationCatalogService(catalog);
        var appCapture = new AppCaptureService(catalogService, host.Query);
        var useCase = new StartCaptureUseCase(
            host.Capture,
            host.Sessions,
            new NetworkInterfaceService(new FakeInterfaces()),
            host.Runner,
            catalogService,
            proxy: null,
            appCapture: appCapture);
        var observed = new List<PacketRecord>();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var workerId = AppIdentityFactory.Create(Worker.Name, Worker.Path);

        // 启动前多选：身份目标（含多开实例）+ 身份排除项 → 仅 chrome 包入库，worker 排除优先。
        var result = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(
                Interface: "1",
                AppIds: [chromeId],
                ExcludeAppIds: [workerId]),
            record => observed.Add(record),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var only = Assert.Single(observed);
        Assert.Equal(100, only.Ownership!.Pid);
        Assert.Equal(1, result.Value!.PacketCount);

        // 仅排除项而无目标：不打开抓包源，返回结构化校验错误。
        var excludeOnly = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(Interface: "1", ExcludeAppIds: [workerId]),
            null,
            CancellationToken.None);
        Assert.False(excludeOnly.IsSuccess);
        Assert.Equal("app.capture.exclude_requires_app", excludeOnly.Error!.Code);
        Assert.Equal(ErrorKind.Validation, excludeOnly.Error.Kind);

        // 宿主未配置应用抓包服务：身份选择返回结构化 Unsupported（不静默退化为全量抓包）。
        var withoutAppCapture = new StartCaptureUseCase(
            host.Capture,
            host.Sessions,
            new NetworkInterfaceService(new FakeInterfaces()),
            host.Runner,
            catalogService);
        var unsupported = await withoutAppCapture.ExecuteAsync(
            new StartCaptureRequestDto(Interface: "1", AppIds: [chromeId]),
            null,
            CancellationToken.None);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal("capture.app.identity_selection_unavailable", unsupported.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error.Kind);
    }

    private static AppCaptureService CreateService(
        FakeApplicationsCatalog catalog,
        out CapturingLogSink log,
        CapturingLogSink? sink = null)
    {
        log = sink ?? new CapturingLogSink();
        return new AppCaptureService(
            new ApplicationCatalogService(catalog),
            new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry())),
            log: log);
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

    private sealed class CapturingLogSink : ILogSink
    {
        public List<LogEntry> Entries { get; } = [];

        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry) => Entries.Add(entry);

        public void Flush()
        {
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

    private sealed class FakeInterfaces : INetworkInterfaceProvider
    {
        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => [Wifi];

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [IPAddress.Parse("10.0.0.1")];

        public string? DetectPrimaryInterface() => Wifi.Id;
    }

    private sealed class DelegateSourceFactory : ICaptureSourceFactory
    {
        private readonly Func<ICaptureSource> _create;

        public DelegateSourceFactory(CaptureSourceKind kind, Func<ICaptureSource> create)
        {
            Kind = kind;
            _create = create;
        }

        public CaptureSourceKind Kind { get; }

        public bool Supports(CaptureOpenOptions options) => true;

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public CaptureCapabilities ProbeCapabilities() => new(SupportsKernelFilter: true);

        public ICaptureSource Create() => _create();
    }

    private sealed class FiniteSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;

        public FiniteSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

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

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask PauseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask ResumeAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => ValueTask.CompletedTask;

        public CaptureStatisticsSnapshot GetStatistics() => new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
