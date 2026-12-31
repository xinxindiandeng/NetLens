namespace NetLens.Services.Tests;

using System.Net;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
using Xunit;

/// <summary>
/// 按应用定向抓包测试：AppId 派生、应用目录选择器解析、用户态连接表过滤（含未来实例/固定实例/子进程/PID 复用）、
/// 以及 StartCaptureUseCase 到 CaptureService 的端到端过滤与会话落库。
/// </summary>
public sealed class ApplicationCaptureTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly NetworkInterfaceInfo Wifi = new("id-eth", "Ethernet", "Intel", IsLoopback: false, IsUp: true, Addresses: ["10.0.0.1"]);

    private static readonly ConnectionOwnerEntry ChromeTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);
    private static readonly ConnectionOwnerEntry ChromeUdp = new(
        ProtocolId.Udp, IPAddress.Parse("10.0.0.1"), 53000, IPAddress.Any, 0, 100);
    private static readonly ConnectionOwnerEntry NotepadTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 22222, IPAddress.Parse("10.0.0.3"), 443, 200);
    private static readonly ConnectionOwnerEntry WorkerTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 15000, IPAddress.Parse("10.0.0.9"), 9000, 150);

    [Fact]
    public void AppIdentityFactory_DerivesStableIdsFromPathOrName()
    {
        var fromPath = AppIdentityFactory.Create("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe");
        var fromSamePathDifferentCase = AppIdentityFactory.Create("CHROME.EXE", @"c:\program files\google\chrome\application\chrome.exe");
        var fromOtherPath = AppIdentityFactory.Create("chrome.exe", @"D:\Portable\chrome.exe");

        Assert.StartsWith("win:path:", fromPath);
        Assert.Equal(fromPath, fromSamePathDifferentCase);
        Assert.NotEqual(fromPath, fromOtherPath);
        Assert.Equal("win:name:chrome", AppIdentityFactory.Create("CHROME.EXE", null));
        Assert.Equal("win:name:unknown", AppIdentityFactory.Create("  ", null));
        Assert.Equal("chrome", AppIdentityFactory.NormalizeName(" Chrome.EXE "));

        var normalized = AppIdentityFactory.TryNormalizePath(@"C:\Program Files\App\app.exe");
        Assert.Equal(normalized, AppIdentityFactory.TryNormalizePath(@"C:\Program Files\App\app.exe"));
        Assert.EndsWith(@"c:\program files\app\app.exe", normalized);
        // Windows 绝对路径的词法规范化与宿主系统无关：统一分隔符、折叠 ./..、去尾部分隔符、转小写。
        Assert.Equal(@"c:\program files\app\app.exe", normalized);
        Assert.Equal(normalized, AppIdentityFactory.TryNormalizePath("C:/Program Files/./App/../App/app.exe"));
        Assert.Equal(@"c:\apps\worker.exe", AppIdentityFactory.TryNormalizePath(@"C:\Apps\worker.exe\"));
        Assert.Equal(@"\\server\share\app.exe", AppIdentityFactory.TryNormalizePath(@"\\SERVER\Share\App.exe"));
        Assert.Null(AppIdentityFactory.TryNormalizePath(null));
        Assert.Null(AppIdentityFactory.FromFileTimeUtc(0));
        Assert.NotNull(AppIdentityFactory.FromFileTimeUtc(T0.UtcTicks));
    }

    [Fact]
    public void ApplicationCatalogService_List_SortsProcessesAndReportsUnavailable()
    {
        var catalog = new FakeApplications { Processes = { Notepad, Chrome, Worker, new RunningProcessInfo(0, "ignored") } };
        var service = new ApplicationCatalogService(catalog);

        var listing = service.List();

        Assert.True(listing.Available);
        Assert.Equal(["chrome.exe", "notepad.exe", "worker.exe"], listing.Processes.Select(process => process.Name));

        catalog.Available = false;
        catalog.Reason = "仅支持 Windows";
        var unavailable = new ApplicationCatalogService(catalog).List();
        Assert.False(unavailable.Available);
        Assert.Equal("仅支持 Windows", unavailable.UnavailableReason);
        Assert.Empty(unavailable.Processes);

        catalog.Available = true;
        catalog.ThrowOnList = true;
        var failed = new ApplicationCatalogService(catalog).List();
        Assert.False(failed.Available);
        Assert.Equal("枚举失败", failed.UnavailableReason);
    }

    [Fact]
    public async Task ListRunningAppsUseCase_MapsItemsAndAvailability()
    {
        using var host = new TestHost();
        var catalog = new FakeApplications { Processes = { Notepad, Chrome, Worker } };
        var useCase = new ListRunningAppsUseCase(new ApplicationCatalogService(catalog), host.Runner);

        var result = await useCase.ExecuteAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.True(dto.Available);
        Assert.Equal([100, 200, 150], dto.Items.Select(item => item.Pid));
        Assert.Equal(@"C:\Program Files\Google\Chrome\Application\chrome.exe", dto.Items[0].Path);

        catalog.Available = false;
        catalog.Reason = "no catalog";
        var unavailable = await useCase.ExecuteAsync(CancellationToken.None);
        Assert.True(unavailable.IsSuccess);
        Assert.False(unavailable.Value!.Available);
        Assert.Equal("no catalog", unavailable.Value.UnavailableReason);
        Assert.Empty(unavailable.Value.Items);
    }

    [Fact]
    public void ApplicationCatalogService_ResolveScope_ResolvesAllSelectorKinds()
    {
        var catalog = new FakeApplications { Processes = { Notepad, Chrome, Worker } };
        var service = new ApplicationCatalogService(catalog);

        var byIndex = service.ResolveScope(["1"], includeChildren: true);
        Assert.True(byIndex.IsSuccess, byIndex.Error?.Message);
        var scope = byIndex.Value!;
        Assert.True(scope.IncludeChildren);
        Assert.Single(scope.Targets);
        var pinned = scope.Targets[0];
        Assert.True(pinned.IsPinned);
        Assert.Equal(100, pinned.Pid);
        Assert.Equal("1", pinned.Label);
        Assert.Equal(T0.UtcTicks, pinned.StartTimeUtcTicks);
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), pinned.AppId);

        var byHash = service.ResolveScope(["#2"]);
        Assert.Equal(200, byHash.Value!.Targets[0].Pid);

        var byPid = service.ResolveScope(["pid:150"]);
        Assert.Equal(150, byPid.Value!.Targets[0].Pid);
        Assert.Equal("pid:150", byPid.Value.Targets[0].Label);

        var byName = service.ResolveScope(["CHROME.EXE", "chrome"]);
        Assert.True(byName.IsSuccess);
        Assert.Single(byName.Value!.Targets);
        var nameTarget = byName.Value.Targets[0];
        Assert.False(nameTarget.IsPinned);
        Assert.Equal("chrome", nameTarget.Name);
        Assert.Equal(AppIdentityFactory.CreateForName("chrome"), nameTarget.AppId);

        var byFullPath = service.ResolveScope([@"C:\Program Files\Google\Chrome\Application\chrome.exe"]);
        Assert.True(byFullPath.IsSuccess);
        Assert.Equal(AppIdentityFactory.CreateForPath(@"c:\program files\google\chrome\application\chrome.exe"), byFullPath.Value!.Targets[0].AppId);
        Assert.Null(byFullPath.Value.Targets[0].Pid);

        var byPartialPath = service.ResolveScope([@"Google\Chrome"]);
        Assert.True(byPartialPath.IsSuccess);
        Assert.Equal(@"c:\program files\google\chrome\application\chrome.exe", byPartialPath.Value!.Targets[0].Path);

        // 尚未启动的完整 .exe 路径：按路径身份匹配未来实例。
        var pending = service.ResolveScope([@"C:\Apps\future.exe"]);
        Assert.True(pending.IsSuccess);
        Assert.Equal(AppIdentityFactory.CreateForPath(@"c:\apps\future.exe"), pending.Value!.Targets[0].AppId);
    }

    [Fact]
    public void ApplicationCatalogService_ResolveScope_RejectsInvalidUnknownOrAmbiguousSelectors()
    {
        var catalog = new FakeApplications
        {
            Processes =
            {
                Chrome,
                new RunningProcessInfo(300, "a.exe", @"C:\Tools\a.exe", T0, 1),
                new RunningProcessInfo(301, "b.exe", @"C:\Other\Tools\b.exe", T0, 1),
            },
        };
        var service = new ApplicationCatalogService(catalog);

        Assert.Equal("capture.app.no_target", service.ResolveScope([]).Error!.Code);
        Assert.Equal(ErrorKind.Validation, service.ResolveScope([""]).Error!.Kind);
        Assert.Equal("capture.app.invalid_selector", service.ResolveScope(["#0"]).Error!.Code);
        Assert.Equal("capture.app.invalid_selector", service.ResolveScope(["pid:abc"]).Error!.Code);
        Assert.Equal("capture.app.not_found", service.ResolveScope(["#99"]).Error!.Code);
        Assert.Equal("capture.app.not_found", service.ResolveScope(["99"]).Error!.Code);
        Assert.Equal("capture.app.not_found", service.ResolveScope(["pid:999"]).Error!.Code);
        Assert.Equal("capture.app.not_found", service.ResolveScope([@"NoSuchDir\missing"]).Error!.Code);

        var ambiguous = service.ResolveScope([@"Tools\"]);
        Assert.False(ambiguous.IsSuccess);
        Assert.Equal("capture.app.ambiguous", ambiguous.Error!.Code);
        Assert.Equal(ErrorKind.Validation, ambiguous.Error.Kind);
        Assert.Contains(@"c:\tools\a.exe", ambiguous.Error.Message);
        Assert.Contains(@"c:\other\tools\b.exe", ambiguous.Error.Message);

        catalog.Available = false;
        catalog.Reason = "仅支持 Windows";
        var unavailable = service.ResolveScope(["chrome"]);
        Assert.False(unavailable.IsSuccess);
        Assert.Equal("capture.app.catalog_unavailable", unavailable.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error.Kind);
    }

    [Fact]
    public void AppScopeFilter_KeepsOnlyTargetPacketsAndAttributesOwnership()
    {
        var catalog = new FakeApplications { Processes = { Chrome, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, ChromeUdp, NotepadTcp } };
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);

        var tcp = Frame(PcapFixture.HttpGetFrame(), 0);
        var udp = Frame(PcapFixture.UdpFrame([10, 0, 0, 1], [8, 8, 8, 8], 53000, 53, [1, 2, 3, 4]), 1);
        var other = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 2);
        var unknown = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, 1000, 0, 0x18, []), 3);
        var inbound = Frame(PcapFixture.TcpFrame([10, 0, 0, 2], [10, 0, 0, 1], 80, 12345, 1000, 0, 0x18, []), 4);
        var malformed = new RawPacket(new byte[20], LinkType: 1, Timestamp: T0, SourceKind: CaptureSourceKind.Pcap);

        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(tcp, out var tcpOwner));
        Assert.Equal(100, tcpOwner!.Pid);
        Assert.Equal("chrome.exe", tcpOwner.ProcessName);
        Assert.Equal(Chrome.Path, tcpOwner.Path);
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), tcpOwner.AppId);
        Assert.Equal(AppAttributionSource.WindowsTcpTable, tcpOwner.Source);
        Assert.Equal(AttributionConfidence.High, tcpOwner.Confidence);

        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(udp, out var udpOwner));
        Assert.Equal(AppAttributionSource.WindowsUdpTable, udpOwner!.Source);

        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(inbound, out var inboundOwner));
        Assert.Equal(100, inboundOwner!.Pid);

        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(other, out var otherOwner));
        Assert.Null(otherOwner);
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(unknown, out _));
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(malformed, out _));

        Assert.Equal(3, filter.KeptCount);
        Assert.Equal(1, filter.DroppedScopeCount);
        Assert.Equal(2, filter.UnresolvedCount);
        Assert.Equal([100], filter.TargetPids);
    }

    [Fact]
    public void AppScopeFilter_IdentityTargetIncludesFutureInstances_PinnedTargetDoesNot()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var future = new RunningProcessInfo(300, "chrome.exe", @"C:\Other\chrome.exe", T0, 1);
        var futureOwner = new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 33333, IPAddress.Parse("10.0.0.5"), 443, 300);
        owners.Entries.Add(futureOwner);
        var futureFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 5], 33333, 443, 1000, 0, 0x18, []), 5);
        var firstFrame = Frame(PcapFixture.HttpGetFrame(), 0);

        var identity = new AppScopeFilter(
            new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]),
            catalog,
            owners,
            TimeSpan.Zero,
            TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, identity.Evaluate(firstFrame, out _));
        catalog.Processes.Add(future);
        Assert.Equal(AppFilterDecision.Keep, identity.Evaluate(futureFrame, out var futureOwnership));
        Assert.Equal(300, futureOwnership!.Pid);

        var pinned = new AppScopeFilter(
            new AppCaptureScope([new AppCaptureTarget(Chrome.Path!, Name: Chrome.Name, Path: AppIdentityFactory.TryNormalizePath(Chrome.Path), Pid: 100, StartTimeUtcTicks: T0.UtcTicks)]),
            catalog,
            owners,
            TimeSpan.Zero,
            TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, pinned.Evaluate(firstFrame, out _));
        Assert.Equal(AppFilterDecision.DropScope, pinned.Evaluate(futureFrame, out _));
    }

    [Fact]
    public void AppScopeFilter_UnresolvedConnectionOrNewProcess_ForcesOneRefreshAndRetries()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        // 大刷新间隔：模拟缓存窗口内新连接/新进程到达，必须靠未命中重试而非周期刷新。
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(Frame(PcapFixture.HttpGetFrame(), 0), out _));
        var forcedBefore = owners.ForcedSnapshotCount;

        // 新连接 + 新进程（短命实例）：连接表未命中 → 强制刷新；进程快照缺 PID → 强制刷新。
        owners.Entries.Add(new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 34567, IPAddress.Parse("10.0.0.9"), 443, 300));
        catalog.Processes.Add(new RunningProcessInfo(300, "chrome.exe", @"C:\Other\chrome.exe", T0, 1));
        var newFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(newFrame, out var ownership));
        Assert.Equal(300, ownership!.Pid);
        Assert.True(owners.ForcedSnapshotCount > forcedBefore);

        // 同一未知端点 500ms 内不重复强制刷新（未归属流量不每包触发系统调用）。
        var unknownFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, 1000, 0, 0x18, []), 2);
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(unknownFrame, out _));
        var forcedAfterUnknown = owners.ForcedSnapshotCount;
        Assert.Equal(AppFilterDecision.DropUnresolved, filter.Evaluate(unknownFrame, out _));
        Assert.Equal(forcedAfterUnknown, owners.ForcedSnapshotCount);
        Assert.Equal(2, filter.KeptCount);
        Assert.Equal(2, filter.UnresolvedCount);
    }

    [Fact]
    public void AppScopeFilter_KeepsTailPacketsAfterConnectionRowAndProcessDisappear()
    {
        var loopback = IPAddress.Parse("127.0.0.1");
        var server = new RunningProcessInfo(400, "server.exe", @"C:\Apps\server.exe", T0, 1);
        var catalog = new FakeApplications { Processes = { Chrome, server } };
        var owners = new FakeOwners
        {
            Entries =
            {
                new ConnectionOwnerEntry(ProtocolId.Tcp, loopback, 40000, loopback, 18080, 100),
                new ConnectionOwnerEntry(ProtocolId.Tcp, loopback, 18080, loopback, 40000, 400),
            },
        };
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        var forward = Frame(PcapFixture.TcpFrame([127, 0, 0, 1], [127, 0, 0, 1], 40000, 18080, 1000, 0, 0x18, []), 0);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(forward, out var first));
        Assert.Equal(100, first!.Pid);
        var forced = owners.ForcedSnapshotCount;

        // 短连接关闭（连接表行消失）且进程退出（进程快照不再包含该 PID）：
        // 反向尾部包仍按归属历史缓存 + 近期进程快照归属到目标进程，不触发额外连接表读取。
        owners.Entries.Clear();
        catalog.Processes.Clear();
        var reverse = Frame(PcapFixture.TcpFrame([127, 0, 0, 1], [127, 0, 0, 1], 18080, 40000, 1000, 0, 0x18, []), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(reverse, out var tail));
        Assert.Equal(100, tail!.Pid);

        var reverse2 = Frame(PcapFixture.TcpFrame([127, 0, 0, 1], [127, 0, 0, 1], 18080, 40000, 1000, 1, 0x18, []), 2);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(reverse2, out var tail2));
        Assert.Equal(100, tail2!.Pid);
        Assert.Equal("chrome.exe", tail2.ProcessName);
        Assert.Equal(forced, owners.ForcedSnapshotCount);
        Assert.Equal(3, filter.KeptCount);
        Assert.Equal(0, filter.DroppedScopeCount);
    }

    [Fact]
    public void AppScopeFilter_NewShortLivedProcess_ResolvedByDescribeWithoutFullSnapshot()
    {
        var catalog = new DescribeApplications();
        catalog.Processes.Add(Chrome);
        catalog.Described[300] = new RunningProcessInfo(300, "curl.exe", @"C:\Windows\System32\curl.exe", T0, 0);
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var scope = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("curl"), Name: "curl")]);
        var filter = new AppScopeFilter(scope, catalog, owners, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(Frame(PcapFixture.HttpGetFrame(), 0), out _));
        var basicCalls = catalog.BasicCalls;

        // 新连接 + 新进程（短命实例）：连接表未命中 → 强制刷新；进程不在快照中 → 单进程按需描述命中，不触发完整进程刷新。
        owners.Entries.Add(new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 34567, IPAddress.Parse("10.0.0.9"), 443, 300));
        var frame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 34567, 443, 1000, 0, 0x18, []), 1);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(frame, out var ownership));
        Assert.Equal(300, ownership!.Pid);
        Assert.Equal(@"C:\Windows\System32\curl.exe", ownership.Path);
        Assert.Equal(basicCalls, catalog.BasicCalls);
        Assert.Equal(1, catalog.DescribeCalls[300]);
    }

    [Fact]
    public void AppScopeFilter_PinnedTarget_UsesDescribeForStartTimeValidation()
    {
        var catalog = new DescribeApplications();
        catalog.Processes.Add(Chrome);
        catalog.Described[100] = Chrome;
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var target = new AppCaptureTarget(
            AppIdentityFactory.CreateForName(Chrome.Name),
            Name: Chrome.Name,
            Pid: 100,
            StartTimeUtcTicks: T0.UtcTicks);
        var filter = new AppScopeFilter(new AppCaptureScope([target]), catalog, owners, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(Frame(PcapFixture.HttpGetFrame(), 0), out var ownership));
        Assert.Equal(100, ownership!.Pid);
        Assert.Equal(@"C:\Program Files\Google\Chrome\Application\chrome.exe", ownership.Path);
        Assert.True(catalog.DescribeCalls[100] >= 1);
    }

    [Fact]
    public void AppScopeFilter_PinnedTargetRejectsPidReuse()
    {
        var target = new AppCaptureTarget(
            AppIdentityFactory.Create(Chrome.Name, Chrome.Path),
            Name: Chrome.Name,
            Path: AppIdentityFactory.TryNormalizePath(Chrome.Path),
            Pid: 100,
            StartTimeUtcTicks: T0.UtcTicks);
        var owners = new FakeOwners { Entries = { ChromeTcp } };
        var frame = Frame(PcapFixture.HttpGetFrame(), 0);

        // 同 PID 但启动时间不同 → 视为 PID 复用，不匹配。
        var reused = new FakeApplications { Processes = { Chrome with { StartTimeUtc = T0.AddHours(1) } } };
        var filter = new AppScopeFilter(new AppCaptureScope([target]), reused, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(frame, out _));
        Assert.Empty(filter.TargetPids);

        // 进程启动时间缺失也不视为同一实例。
        var unknownStart = new FakeApplications { Processes = { Chrome with { StartTimeUtc = null } } };
        var unknownFilter = new AppScopeFilter(new AppCaptureScope([target]), unknownStart, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.DropScope, unknownFilter.Evaluate(frame, out _));
        Assert.Empty(unknownFilter.TargetPids);

        // 启动时间一致（允许秒级误差）正常保留。
        var same = new FakeApplications { Processes = { Chrome with { StartTimeUtc = T0.AddMilliseconds(200) } } };
        var sameFilter = new AppScopeFilter(new AppCaptureScope([target]), same, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, sameFilter.Evaluate(frame, out _));
    }

    [Fact]
    public void AppScopeFilter_IncludeChildrenKeepsDescendantsOnlyWhenEnabled()
    {
        var grandChild = new RunningProcessInfo(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);
        var catalog = new FakeApplications { Processes = { Chrome, Worker, grandChild, Notepad } };
        var owners = new FakeOwners
        {
            Entries =
            {
                ChromeTcp,
                WorkerTcp,
                NotepadTcp,
                new ConnectionOwnerEntry(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 16000, IPAddress.Parse("10.0.0.10"), 9000, 160),
            },
        };
        var frames = new[]
        {
            Frame(PcapFixture.HttpGetFrame(), 0),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 10], 16000, 9000, 1000, 0, 0x18, []), 2),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 3),
        };
        var target = new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome");

        var withChildren = new AppScopeFilter(new AppCaptureScope([target], IncludeChildren: true), catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, withChildren.Evaluate(frames[0], out _));
        Assert.Equal([100, 150, 160], withChildren.TargetPids.Order());
        Assert.Equal(AppFilterDecision.Keep, withChildren.Evaluate(frames[1], out var workerOwner));
        Assert.Equal(150, workerOwner!.Pid);
        Assert.Equal(AppFilterDecision.Keep, withChildren.Evaluate(frames[2], out var helperOwner));
        Assert.Equal(160, helperOwner!.Pid);
        Assert.Equal(AppFilterDecision.DropScope, withChildren.Evaluate(frames[3], out _));

        var withoutChildren = new AppScopeFilter(new AppCaptureScope([target]), catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, withoutChildren.Evaluate(frames[0], out _));
        Assert.Equal([100], withoutChildren.TargetPids);
        Assert.Equal(AppFilterDecision.DropScope, withoutChildren.Evaluate(frames[1], out _));
        Assert.Equal(AppFilterDecision.DropScope, withoutChildren.Evaluate(frames[2], out _));
    }

    [Fact]
    public void AppScopeFilter_LoopbackBothEndpointsLocal_PrefersTargetEndpoint()
    {
        var server = new RunningProcessInfo(400, "server.exe", @"C:\Apps\server.exe", T0, 1);
        var catalog = new FakeApplications { Processes = { Chrome, server } };
        var loopback = IPAddress.Parse("127.0.0.1");
        var owners = new FakeOwners
        {
            Entries =
            {
                new ConnectionOwnerEntry(ProtocolId.Tcp, loopback, 40000, loopback, 18080, 100),
                new ConnectionOwnerEntry(ProtocolId.Tcp, loopback, 18080, loopback, 40000, 400),
            },
        };
        var frame = Frame(PcapFixture.TcpFrame([127, 0, 0, 1], [127, 0, 0, 1], 40000, 18080, 1000, 0, 0x18, []), 0);

        var chromeTarget = new AppScopeFilter(
            new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]),
            catalog,
            owners,
            TimeSpan.Zero,
            TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, chromeTarget.Evaluate(frame, out var chromeOwner));
        Assert.Equal(100, chromeOwner!.Pid);

        var serverTarget = new AppScopeFilter(
            new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("server"), Name: "server")]),
            catalog,
            owners,
            TimeSpan.Zero,
            TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.Keep, serverTarget.Evaluate(frame, out var serverOwner));
        Assert.Equal(400, serverOwner!.Pid);

        var unrelated = new AppScopeFilter(
            new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("notepad"), Name: "notepad")]),
            catalog,
            owners,
            TimeSpan.Zero,
            TimeSpan.Zero);
        Assert.Equal(AppFilterDecision.DropScope, unrelated.Evaluate(frame, out _));
    }

    [Fact]
    public async Task StartCaptureUseCase_AppScope_FiltersAndStoresOnlyTargetPackets()
    {
        var catalog = new FakeApplications { Processes = { Chrome, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, ChromeUdp, NotepadTcp } };
        var frames = new[]
        {
            Frame(PcapFixture.HttpGetFrame(), 0),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 1),
            Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 4], 44444, 443, 1000, 0, 0x18, []), 2),
            Frame(PcapFixture.UdpFrame([10, 0, 0, 1], [8, 8, 8, 8], 53000, 53, [9, 8, 7, 6]), 3),
        };
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)),
            applications: catalog,
            connectionOwners: owners);
        var useCase = new StartCaptureUseCase(
            host.Capture,
            host.Sessions,
            new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi])),
            host.Runner,
            new ApplicationCatalogService(catalog));
        var observed = new List<PacketRecord>();

        var result = await useCase.ExecuteAsync(
            new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]),
            record => observed.Add(record),
            CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var dto = result.Value!;
        Assert.Equal(CaptureMode.Application, dto.Mode);
        Assert.Equal(2, dto.PacketCount);
        Assert.Equal(frames[0].CapturedLength + frames[3].CapturedLength, dto.ByteCount);
        Assert.Equal(2, observed.Count);
        Assert.All(observed, record => Assert.Equal(100, record.Ownership!.Pid));
        Assert.Equal(AppAttributionSource.WindowsTcpTable, observed[0].Ownership!.Source);
        Assert.Equal(AppAttributionSource.WindowsUdpTable, observed[1].Ownership!.Source);
        Assert.All(observed, record => Assert.Null(record.Buffer));

        var session = await host.Sessions.GetAsync(dto.SessionId, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(CaptureMode.Application, session!.Mode);
        Assert.Equal(2, session.PacketCount);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task StartCaptureUseCase_AppScope_ReturnsStructuredErrorsWhenUnavailable()
    {
        var catalog = new FakeApplications { Processes = { Chrome } };
        var frames = new[] { Frame(PcapFixture.HttpGetFrame(), 0) };

        // 1) 宿主未提供应用目录服务。
        using (var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)), applications: catalog))
        {
            var useCase = new StartCaptureUseCase(
                host.Capture,
                host.Sessions,
                new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi])),
                host.Runner);
            var result = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]), null, CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal("capture.app.unavailable", result.Error!.Code);
        }

        // 2) 进程目录不可用。
        catalog.Available = false;
        catalog.Reason = "仅支持 Windows";
        using (var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)), applications: catalog))
        {
            var useCase = new StartCaptureUseCase(
                host.Capture,
                host.Sessions,
                new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi])),
                host.Runner,
                new ApplicationCatalogService(catalog));
            var result = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]), null, CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal("capture.app.catalog_unavailable", result.Error!.Code);
            Assert.Equal(ErrorKind.Unsupported, result.Error.Kind);
        }

        // 3) 连接表读取器不可用。
        catalog.Available = true;
        var owners = new FakeOwners { Available = false, Reason = "no table" };
        using (var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames)), applications: catalog, connectionOwners: owners))
        {
            var useCase = new StartCaptureUseCase(
                host.Capture,
                host.Sessions,
                new NetworkInterfaceService(new FakeInterfaces(available: true, reason: null, [Wifi])),
                host.Runner,
                new ApplicationCatalogService(catalog));
            var result = await useCase.ExecuteAsync(new StartCaptureRequestDto(Interface: "1", Apps: ["chrome"]), null, CancellationToken.None);
            Assert.False(result.IsSuccess);
            Assert.Equal("capture.app.owner_table_unavailable", result.Error!.Code);
        }

        // 4) CaptureService 未注入依赖时直接抛结构化异常（不创建会话）。
        using (var host = new TestHost(extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => new FiniteSource(frames))))
        {
            var plan = new CaptureSessionPlan(
                CaptureMode.Application,
                CaptureSourceKind.Pcap,
                new CaptureOpenOptions(Interfaces: [new InterfaceSelector("id-eth", "Ethernet")]),
                "app-no-deps",
                AppScope: new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]));
            var ex = await Assert.ThrowsAsync<NetLensException>(() => host.Capture.StartAsync(plan, CancellationToken.None));
            Assert.Equal("capture.app.unavailable", ex.Error.Code);
            var sessions = await host.ListUseCase().ExecuteAsync(CancellationToken.None);
            Assert.Empty(sessions.Value!);
        }
    }

    private static RawPacket Frame(byte[] frame, int index) =>
        new(
            frame,
            LinkType: 1,
            Timestamp: T0.AddMilliseconds(index * 10),
            SourceKind: CaptureSourceKind.Pcap);

    private sealed class FakeApplications : IApplicationCatalog
    {
        public List<RunningProcessInfo> Processes { get; } = [];

        public bool Available { get; set; } = true;

        public string? Reason { get; set; }

        public bool ThrowOnList { get; set; }

        public bool IsAvailable(out string? reason)
        {
            reason = Reason;
            return Available;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses()
        {
            if (ThrowOnList)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Network, "capture.app.enumerate_failed", "枚举失败"));
            }

            return [.. Processes];
        }
    }

    /// <summary>支持轻量列表与单进程按需描述的进程目录（模拟 WindowsProcessCatalog 的快速路径）。</summary>
    private sealed class DescribeApplications : IApplicationCatalog
    {
        public List<RunningProcessInfo> Processes { get; } = [];

        public Dictionary<int, RunningProcessInfo> Described { get; } = [];

        public Dictionary<int, int> DescribeCalls { get; } = [];

        public int BasicCalls { get; private set; }

        public bool IsAvailable(out string? reason)
        {
            reason = null;
            return true;
        }

        public IReadOnlyList<RunningProcessInfo> ListProcesses() => [.. Processes];

        public IReadOnlyList<RunningProcessInfo> ListProcessesBasic()
        {
            BasicCalls++;
            return [.. Processes.Select(process => process with { Path = null, StartTimeUtc = null })];
        }

        public RunningProcessInfo? TryDescribe(int pid)
        {
            DescribeCalls[pid] = DescribeCalls.GetValueOrDefault(pid) + 1;
            return Described.GetValueOrDefault(pid);
        }
    }

    private sealed class FakeOwners : IConnectionOwnerProvider    {
        public List<ConnectionOwnerEntry> Entries { get; } = [];

        public bool Available { get; set; } = true;

        public string? Reason { get; set; }

        public int ForcedSnapshotCount { get; private set; }

        public bool IsAvailable(out string? reason)
        {
            reason = Reason;
            return Available;
        }

        public IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false)
        {
            if (forceRefresh)
            {
                ForcedSnapshotCount++;
            }

            return [.. Entries];
        }
    }

    private sealed class FakeInterfaces : INetworkInterfaceProvider
    {
        private readonly bool _available;
        private readonly string? _reason;
        private readonly IReadOnlyList<NetworkInterfaceInfo> _items;

        public FakeInterfaces(bool available, string? reason, IReadOnlyList<NetworkInterfaceInfo> items)
        {
            _available = available;
            _reason = reason;
            _items = items;
        }

        public bool IsAvailable(out string? reason)
        {
            reason = _reason;
            return _available;
        }

        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => _items;

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [];

        public string? DetectPrimaryInterface() => _items.Count > 0 ? _items[0].Id : null;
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

        public async IAsyncEnumerable<RawPacket> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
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
