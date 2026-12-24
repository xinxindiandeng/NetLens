namespace NetLens.Services.Tests;

using System.Net;
using System.Runtime.CompilerServices;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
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
/// 会话中目标热更新测试（§21.7.2）：范围控制器状态机与错误码、过滤器范围原子替换、
/// AppCaptureService.UpdateTargetsAsync（校验/日志/控制器缺失）、UpdateCaptureTargetsUseCase 映射与错误，
/// 以及抓包进行中真实热切换目标（不中断、已有包与序号不变、新目标后续生效）。
/// </summary>
public sealed class CaptureScopeUpdateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly RunningProcessInfo Helper = new(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);

    private static readonly ConnectionOwnerEntry ChromeTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80, 100);
    private static readonly ConnectionOwnerEntry WorkerTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 15000, IPAddress.Parse("10.0.0.9"), 9000, 150);
    private static readonly ConnectionOwnerEntry HelperTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 16000, IPAddress.Parse("10.0.0.10"), 9000, 160);
    private static readonly ConnectionOwnerEntry NotepadTcp = new(
        ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 22222, IPAddress.Parse("10.0.0.3"), 443, 200);

    [Fact]
    public void CaptureScopeController_TracksActiveSessionsAndValidatesUpdates()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp } };
        var initial = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        var controller = new CaptureScopeController();

        // 未登记会话：不是抓包中；更新返回 NotFound 而不是 invalid_session。
        Assert.False(controller.IsCapturing(1));
        Assert.Null(controller.CurrentScope(1));
        Assert.Equal("capture.app.invalid_session", controller.UpdateScope(0, initial).Error!.Code);
        Assert.Equal(ErrorKind.Validation, controller.UpdateScope(-1, initial).Error!.Kind);
        Assert.Equal("capture.app.no_target", controller.UpdateScope(1, new AppCaptureScope([])).Error!.Code);
        Assert.Equal("capture.app.no_target", controller.UpdateScope(1, null!).Error!.Code);
        var inactive = controller.UpdateScope(1, initial);
        Assert.False(inactive.IsSuccess);
        Assert.Equal("capture.app.session_not_active", inactive.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, inactive.Error.Kind);

        // 网卡模式登记空过滤器：是“抓包中”，但没有应用范围，热更新给出明确的不支持错误而不是静默切全量。
        controller.Register(1, filter: null);
        Assert.True(controller.IsCapturing(1));
        Assert.Null(controller.CurrentScope(1));
        var notApp = controller.UpdateScope(1, initial);
        Assert.False(notApp.IsSuccess);
        Assert.Equal("capture.app.scope_not_enabled", notApp.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, notApp.Error.Kind);

        // 应用模式：当前范围可读；更新原子替换过滤器范围，控制器与过滤器读到同一新范围。
        controller.Register(2, filter);
        Assert.True(controller.IsCapturing(2));
        Assert.Same(initial, controller.CurrentScope(2));
        var replacement = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("worker"), Name: "worker")], IncludeChildren: true);
        var updated = controller.UpdateScope(2, replacement);
        Assert.True(updated.IsSuccess);
        Assert.Same(replacement, updated.Value);
        Assert.Same(replacement, controller.CurrentScope(2));
        Assert.Same(replacement, filter.Scope);

        // 注销后可重复调用；之后更新按“未在抓包”处理。
        controller.Unregister(2);
        controller.Unregister(2);
        Assert.False(controller.IsCapturing(2));
        Assert.Equal("capture.app.session_not_active", controller.UpdateScope(2, initial).Error!.Code);
    }

    [Fact]
    public void AppScopeFilter_UpdateScope_SwitchesTargetsChildrenAndExcludes()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var initial = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);

        var chromeFrame = ChromeFrame(0);
        var workerFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1);
        var helperFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 10], 16000, 9000, 1000, 0, 0x18, []), 2);
        var notepadFrame = Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 3], 22222, 443, 1000, 0, 0x18, []), 3);

        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(chromeFrame, out var chromeOwner));
        Assert.Equal(100, chromeOwner!.Pid);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(workerFrame, out _));
        Assert.Equal([100], filter.TargetPids);

        // 热切换为 worker（含子进程）：下一帧立即按新范围判定，旧目标不再保留。
        var workerScope = new AppCaptureScope(
            [new AppCaptureTarget(AppIdentityFactory.CreateForName("worker"), Name: "worker")],
            IncludeChildren: true);
        filter.UpdateScope(workerScope);
        Assert.Same(workerScope, filter.Scope);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(chromeFrame, out _));
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(workerFrame, out var workerOwner));
        Assert.Equal(150, workerOwner!.Pid);
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(helperFrame, out var helperOwner));
        Assert.Equal(160, helperOwner!.Pid);
        Assert.Equal([150, 160], filter.TargetPids.OrderBy(pid => pid));

        // 再加入排除项（helper）：排除优先，稳定命中 DropScope；只保留 worker。
        var excludedScope = new AppCaptureScope(
            [new AppCaptureTarget(AppIdentityFactory.CreateForName("worker"), Name: "worker")],
            IncludeChildren: true,
            Excludes: [new AppCaptureTarget(AppIdentityFactory.CreateForName("helper"), Name: "helper")]);
        filter.UpdateScope(excludedScope);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(helperFrame, out _));
        Assert.Equal(AppFilterDecision.Keep, filter.Evaluate(workerFrame, out _));
        Assert.Equal([150], filter.TargetPids);
        Assert.Equal(AppFilterDecision.DropScope, filter.Evaluate(notepadFrame, out _));
    }

    [Fact]
    public async Task AppCaptureService_UpdateTargets_ValidatesResolvesAndLogsUpdate()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var initial = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        var controller = new CaptureScopeController();
        controller.Register(1, filter);
        var log = new CapturingLogSink();
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var service = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            log: log,
            scopes: controller);

        Assert.Equal("capture.app.invalid_session", (await service.UpdateTargetsAsync(0, new AppCaptureSelection(Selectors: ["worker"]), CancellationToken.None)).Error!.Code);
        Assert.Equal("capture.app.no_target", (await service.UpdateTargetsAsync(1, null, CancellationToken.None)).Error!.Code);
        Assert.Equal("capture.app.exclude_conflict", (await service.UpdateTargetsAsync(
            1,
            new AppCaptureSelection(Selectors: ["worker"], ExcludeSelectors: ["worker"]),
            CancellationToken.None)).Error!.Code);

        var updated = await service.UpdateTargetsAsync(
            1,
            new AppCaptureSelection(Selectors: ["worker"], ExcludeSelectors: ["helper"], IncludeChildren: true),
            CancellationToken.None);
        Assert.True(updated.IsSuccess, updated.Error?.Message);
        var result = updated.Value!;
        Assert.Equal(1, result.SessionId);
        Assert.Equal(T0, result.UpdatedAtUtc);
        Assert.True(result.Scope.IncludeChildren);
        var target = Assert.Single(result.Scope.Targets);
        Assert.Equal(AppIdentityFactory.CreateForName("worker"), target.AppId);
        Assert.Equal("worker", target.Name);
        var exclude = Assert.Single(result.Scope.Excludes!);
        Assert.False(exclude.IsPinned);
        Assert.Equal("helper", exclude.Name);
        Assert.Equal(AppIdentityFactory.CreateForName("helper"), exclude.AppId);
        Assert.Same(result.Scope, filter.Scope);
        Assert.Same(result.Scope, controller.CurrentScope(1));

        var entry = Assert.Single(log.Entries, item => item.EventId == LogEvents.AttributionScopeEstablished);
        Assert.Contains("应用范围更新：会话 1", entry.Message);
        Assert.Equal(1L, entry.SessionId);

        var notActive = await service.UpdateTargetsAsync(2, new AppCaptureSelection(Selectors: ["worker"]), CancellationToken.None);
        Assert.Equal("capture.app.session_not_active", notActive.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, notActive.Error.Kind);

        // 宿主未提供范围控制器：明确不支持，不静默忽略更新。
        var withoutController = new AppCaptureService(new ApplicationCatalogService(catalog), query);
        var unavailable = await withoutController.UpdateTargetsAsync(1, new AppCaptureSelection(Selectors: ["worker"]), CancellationToken.None);
        Assert.Equal("capture.app.scope_unavailable", unavailable.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error.Kind);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.UpdateTargetsAsync(1, new AppCaptureSelection(Selectors: ["worker"]), new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task UpdateCaptureTargetsUseCase_MapsScopeAndPropagatesErrors()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        using var host = new TestHost(applications: catalog, connectionOwners: owners);
        var initial = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        host.Scopes.Register(1, filter);
        var appCapture = new AppCaptureService(new ApplicationCatalogService(catalog), host.Query, scopes: host.Scopes);
        var useCase = new UpdateCaptureTargetsUseCase(appCapture, new UseCaseRunner());

        var ok = await useCase.ExecuteAsync(
            new UpdateCaptureTargetsCommand(
                SessionId: 1,
                Selectors: ["pid:150"],
                ExcludeSelectors: ["helper"],
                IncludeChildren: true),
            CancellationToken.None);
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        var dto = ok.Value!;
        Assert.Equal(1, dto.SessionId);
        Assert.True(dto.Scope.IncludeChildren);
        var target = Assert.Single(dto.Scope.Targets);
        Assert.Equal(AppIdentityFactory.Create(Worker.Name, Worker.Path), target.AppId);
        Assert.Equal(150, target.Pid);
        Assert.True(target.IsPinned);
        Assert.Equal("worker.exe", target.Name);
        Assert.Equal(AppIdentityFactory.TryNormalizePath(Worker.Path), target.Path);
        Assert.Equal("pid:150", target.Label);
        var exclude = Assert.Single(dto.Scope.Excludes);
        Assert.Equal(AppIdentityFactory.CreateForName("helper"), exclude.AppId);
        Assert.False(exclude.IsPinned);
        Assert.Equal("helper", exclude.Name);
        Assert.NotEqual(default, dto.UpdatedAtUtc);

        var invalid = await useCase.ExecuteAsync(new UpdateCaptureTargetsCommand(0, Selectors: ["worker"]), CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("app.capture.invalid_session", invalid.Error!.Code);
        Assert.Equal(ErrorKind.Validation, invalid.Error.Kind);

        var nullCommand = await useCase.ExecuteAsync(null, CancellationToken.None);
        Assert.False(nullCommand.IsSuccess);
        Assert.Equal("app.capture.invalid_session", nullCommand.Error!.Code);

        var notActive = await useCase.ExecuteAsync(new UpdateCaptureTargetsCommand(9999, Selectors: ["worker"]), CancellationToken.None);
        Assert.False(notActive.IsSuccess);
        Assert.Equal("capture.app.session_not_active", notActive.Error!.Code);
    }

    [Fact]
    public async Task Capture_UpdateTargetsMidCapture_SwapsFilterKeepsExistingPacketsAndSequence()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var source = new GatedSource([ChromeFrame(0), Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1), ChromeFrame(2)]);
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => source),
            applications: catalog,
            connectionOwners: owners);
        var catalogService = new ApplicationCatalogService(catalog);
        var appCapture = new AppCaptureService(catalogService, host.Query, scopes: host.Scopes);
        var scope = appCapture.BuildScope(new AppCaptureSelection(Selectors: ["chrome"]));
        Assert.True(scope.IsSuccess, scope.Error?.Message);

        var plan = new CaptureSessionPlan(
            CaptureMode.Application,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(),
            "hot-update",
            BatchMax: 1,
            AppScope: scope.Value!);
        var captureTask = host.Capture.StartAsync(plan, CancellationToken.None);
        await source.ReachedGate.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var sessions = await host.Store.ListSessionsAsync(CancellationToken.None);
        var sessionId = Assert.Single(sessions).Id;
        Assert.True(host.Scopes.IsCapturing(sessionId));
        Assert.Single(host.Scopes.CurrentScope(sessionId)!.Targets);

        // 抓包等待在第二帧前：热切换目标为 worker，已有首帧（chrome）已落库且序号不变。
        var updated = await appCapture.UpdateTargetsAsync(
            sessionId,
            new AppCaptureSelection(Selectors: ["worker"]),
            CancellationToken.None);
        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(AppIdentityFactory.CreateForName("worker"), Assert.Single(host.Capture.GetAppScope(sessionId)!.Targets).AppId);
        source.Release();

        var handle = await captureTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(sessionId, handle.SessionId);
        Assert.False(host.Scopes.IsCapturing(sessionId));
        Assert.Null(host.Scopes.CurrentScope(sessionId));

        var packets = new List<PacketRecord>();
        await foreach (var packet in host.Store.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
        {
            packets.Add(packet);
        }

        // 首帧 chrome 保留（旧范围），第二帧 worker 保留（新范围），第三帧 chrome 被丢弃（新范围）；序号 1/2 连续不重排。
        Assert.Equal([1L, 2L], packets.Select(packet => packet.Sequence));
        Assert.Equal([100, 150], packets.Select(packet => packet.Ownership!.Pid));
        Assert.Equal(AppIdentityFactory.Create(Worker.Name, Worker.Path), packets[1].Ownership!.AppId);
        var session = await host.Store.GetSessionAsync(sessionId, CancellationToken.None);
        Assert.Equal(2, session!.PacketCount);
    }

    [Fact]
    public async Task CaptureEvents_PublishedOnUpdateAndCaptureLifecycle()
    {
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper, Notepad } };
        var owners = new FakeOwners { Entries = { ChromeTcp, WorkerTcp, HelperTcp, NotepadTcp } };
        var bus = new TypedAppEventBus();
        var scopeChanges = new List<CaptureScopeChanged>();
        var stateChanges = new List<CaptureStateChanged>();
        using var scopeSub = bus.Subscribe<CaptureScopeChanged>((change, _) =>
        {
            scopeChanges.Add(change);
            return ValueTask.CompletedTask;
        });
        using var stateSub = bus.Subscribe<CaptureStateChanged>((change, _) =>
        {
            stateChanges.Add(change);
            return ValueTask.CompletedTask;
        });

        // 1) 会话中热更新成功：发布 CaptureScopeChanged（会话、范围、生效时间与返回结果一致）。
        var initial = new AppCaptureScope([new AppCaptureTarget(AppIdentityFactory.CreateForName("chrome"), Name: "chrome")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        var controller = new CaptureScopeController();
        controller.Register(1, filter);
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var service = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            scopes: controller,
            events: bus);
        var updated = await service.UpdateTargetsAsync(1, new AppCaptureSelection(Selectors: ["worker"], IncludeChildren: true), CancellationToken.None);
        Assert.True(updated.IsSuccess, updated.Error?.Message);
        var single = Assert.Single(scopeChanges);
        Assert.Equal(1, single.SessionId);
        Assert.Same(updated.Value!.Scope, single.Scope);
        Assert.Equal(T0, single.UpdatedAtUtc);
        Assert.True(single.Scope.IncludeChildren);

        // 2) 抓包生命周期：启动后发 CaptureStateChanged(true) 与初始范围，结束（含取消收尾）发 CaptureStateChanged(false)。
        scopeChanges.Clear();
        var source = new GatedSource([Frame(PcapFixture.HttpGetFrame(), 0), Frame(PcapFixture.TcpFrame([10, 0, 0, 1], [10, 0, 0, 9], 15000, 9000, 1000, 0, 0x18, []), 1)]);
        using var host = new TestHost(
            extraFactory: new DelegateSourceFactory(CaptureSourceKind.Pcap, () => source),
            applications: catalog,
            connectionOwners: owners,
            events: bus);
        var plan = new CaptureSessionPlan(
            CaptureMode.Application,
            CaptureSourceKind.Pcap,
            new CaptureOpenOptions(),
            "event-scope",
            BatchMax: 1,
            AppScope: initial);
        var captureTask = host.Capture.StartAsync(plan, CancellationToken.None);
        await source.ReachedGate.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var started = Assert.Single(scopeChanges);
        Assert.Same(initial, started.Scope);
        Assert.Contains(stateChanges, change => change.Capturing && change.SessionId == started.SessionId);
        Assert.DoesNotContain(stateChanges, change => !change.Capturing);

        source.Release();
        var handle = await captureTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(started.SessionId, handle.SessionId);
        var stopped = Assert.Single(stateChanges, change => !change.Capturing);
        Assert.Equal(handle.SessionId, stopped.SessionId);
    }

    private static RawPacket ChromeFrame(int index) => Frame(PcapFixture.HttpGetFrame(), index);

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

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;

        public long TimestampNanos => now.ToUnixTimeMilliseconds() * 1_000_000;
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

    private sealed class GatedSource : ICaptureSource
    {
        private readonly IReadOnlyList<RawPacket> _frames;
        private readonly TaskCompletionSource<bool> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public GatedSource(IReadOnlyList<RawPacket> frames) => _frames = frames;

        public TaskCompletionSource<bool> ReachedGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

        public CaptureCapabilities Capabilities => new(SupportsKernelFilter: true);

        public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct) => ValueTask.CompletedTask;

        public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
        {
            yield return _frames[0];
            ReachedGate.TrySetResult(true);
            await _gate.Task.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            for (var i = 1; i < _frames.Count; i++)
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                yield return _frames[i];
            }
        }

        public void Release() => _gate.TrySetResult(true);

        public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
