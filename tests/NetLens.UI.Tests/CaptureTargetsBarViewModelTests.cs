namespace NetLens.UI.Tests;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Storage;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
using NetLens.Services.Query;
using NetLens.UI;
using Xunit;

/// <summary>
/// 目标条视图模型测试（§21.7.2）：范围事件投影为按 AppId 聚合的 chips（多实例合并/身份目标含未来实例）、
/// 停止清空、空闲与最后目标的拒绝语义、真实热更新（添加/移除/切换子进程保留排除项与实例语义）、
/// 归属统计警告阈值与汇总读取失败的只读提示。
/// </summary>
public sealed class CaptureTargetsBarViewModelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly RunningProcessInfo Helper = new(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);

    [Fact]
    public async Task CaptureTargetsBar_FollowsScopeEvents_GroupsChipsAndResetsOnStop()
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new TypedAppEventBus();
        var bar = new CaptureTargetsBarViewModel(events: bus);
        Assert.False(bar.IsActive);
        Assert.Null(bar.SessionId);
        Assert.Empty(bar.Chips);
        Assert.False(bar.HasChips);

        var chromeId = AppIdentityFactory.CreateForName("chrome");
        var workerId = AppIdentityFactory.CreateForName("worker");
        var scope = new AppCaptureScope(
            [
                new AppCaptureTarget(chromeId, Name: "chrome.exe", Pid: 100, StartTimeUtcTicks: T0.UtcTicks, Label: "pid:100"),
                new AppCaptureTarget(chromeId, Name: "chrome.exe", Pid: 101, StartTimeUtcTicks: T0.UtcTicks, Label: "pid:101"),
                new AppCaptureTarget(workerId, Name: "worker", Path: @"c:\apps\worker.exe"),
            ],
            IncludeChildren: true);

        // 启动顺序与抓包服务一致：先状态（抓包中），再初始范围。
        await bus.PublishAsync(new CaptureStateChanged(7, Capturing: true), ct);
        await bus.PublishAsync(new CaptureScopeChanged(7, scope, T0), ct);

        Assert.True(bar.IsActive);
        Assert.Equal(7L, bar.SessionId!.Value);
        Assert.True(bar.IncludeChildren);
        Assert.True(bar.IncludeFutureInstances);
        Assert.Contains("目标已同步：3 个目标", bar.StatusText);
        Assert.Equal(2, bar.Chips.Count);

        // 同一 AppId 的多个固定实例合并为一个 chip（PID 升序，实例数 2）；身份目标单独标注含未来实例。
        var chrome = bar.Chips[0];
        Assert.Equal(chromeId, chrome.AppId);
        Assert.Equal("chrome.exe", chrome.Name);
        Assert.True(chrome.IsPinned);
        Assert.False(chrome.IncludesFutureInstances);
        Assert.Equal([100, 101], chrome.Pids);
        Assert.Equal(2, chrome.InstanceCount);

        var worker = bar.Chips[1];
        Assert.Equal(workerId, worker.AppId);
        Assert.Equal("worker", worker.Name);
        Assert.False(worker.IsPinned);
        Assert.True(worker.IncludesFutureInstances);
        Assert.Empty(worker.Pids);
        Assert.Equal(0, worker.InstanceCount);

        // 其他会话的迟到范围事件不覆盖当前目标条。
        await bus.PublishAsync(new CaptureScopeChanged(8, new AppCaptureScope([new AppCaptureTarget(workerId, Name: "worker")]), T0), ct);
        Assert.Equal(7L, bar.SessionId!.Value);
        Assert.Equal(2, bar.Chips.Count);

        // 抓包结束：目标条清空且不残留统计/警告/子进程开关。
        await bus.PublishAsync(new CaptureStateChanged(7, Capturing: false), ct);
        Assert.False(bar.IsActive);
        Assert.Null(bar.SessionId);
        Assert.Empty(bar.Chips);
        Assert.False(bar.IncludeChildren);
        Assert.Null(bar.Stats);
        Assert.Null(bar.Warning);
        Assert.Contains("抓包已结束", bar.StatusText);
    }

    [Fact]
    public async Task CaptureTargetsBar_IdleGuards_AndLastTargetRemovalIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new TypedAppEventBus();
        var bar = new CaptureTargetsBarViewModel(events: bus);

        // 空闲时所有操作给出可读失败提示，不抛异常、不改变状态。
        await bar.RemoveAppAsync("chrome");
        Assert.StartsWith("失败：", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("没有进行中的按应用抓包", bar.StatusText);
        await bar.RemoveAppAsync("   ");
        Assert.Contains("应用 ID 不能为空", bar.StatusText);
        await bar.ToggleChildrenAsync();
        Assert.Contains("没有进行中的按应用抓包", bar.StatusText);
        await bar.AddAppAsync(0);
        Assert.Contains("PID 非法", bar.StatusText);
        await bar.AddAppAsync(100);
        Assert.Contains("没有进行中的按应用抓包", bar.StatusText);
        await bar.RefreshStatsAsync(ct);
        Assert.Null(bar.Stats);
        Assert.Null(bar.Warning);

        // 单目标时移除最后一个目标：明确拒绝（不清空目标、不静默退化为全量抓包）。
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var single = new AppCaptureScope([new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Chrome.Pid, T0.UtcTicks, "pid:100")]);
        await bus.PublishAsync(new CaptureScopeChanged(1, single, T0), ct);
        Assert.Single(bar.Chips);

        await bar.RemoveAppAsync(chromeId);
        Assert.Contains("至少保留一个抓包目标", bar.StatusText);
        Assert.Contains("不会退化为全量抓包", bar.StatusText);
        Assert.Single(bar.Chips);

        await bar.RemoveAppAsync("not-exist");
        Assert.Contains("不存在应用", bar.StatusText);
        Assert.Single(bar.Chips);
    }

    [Fact]
    public async Task RemoveToggleAndAdd_SubmitRealHotUpdates_AndKeepScopeSemantics()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper } };
        var owners = new FakeOwners();
        var bus = new TypedAppEventBus();
        var controller = new CaptureScopeController();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var initial = new AppCaptureScope(
            [new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Chrome.Pid, T0.UtcTicks, "pid:100")],
            IncludeChildren: true);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        controller.Register(1, filter);

        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var appCapture = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            scopes: controller,
            events: bus);
        var useCase = new UpdateCaptureTargetsUseCase(appCapture, new UseCaseRunner());
        var summary = new GetAppCaptureSummaryUseCase(appCapture, new UseCaseRunner());
        var bar = new CaptureTargetsBarViewModel(useCase, summary, bus);

        await bus.PublishAsync(new CaptureStateChanged(1, Capturing: true), ct);
        await bus.PublishAsync(new CaptureScopeChanged(1, initial, T0), ct);
        Assert.Single(bar.Chips);
        Assert.True(bar.IncludeChildren);

        // 添加运行中应用 PID 150：真实热更新（保留子进程开关），控制器/过滤器/目标条一致为 2 个固定实例目标。
        await bar.AddAppAsync(Worker.Pid);
        Assert.Contains("已添加目标（PID 150）", bar.StatusText);
        Assert.Contains("已有包与序号不变", bar.StatusText);
        Assert.Equal(2, bar.Chips.Count);
        Assert.Equal(2, bar.Chips.Sum(chip => chip.InstanceCount));
        var live = controller.CurrentScope(1)!;
        Assert.Equal(2, live.Targets.Count);
        Assert.True(live.IncludeChildren);
        Assert.Same(live, filter.Scope);
        Assert.Equal([100, 150], live.Targets.Select(target => target.Pid!.Value).OrderBy(pid => pid));

        // 重复添加同一 PID：只提示，不发起更新、不改变范围引用。
        await bar.AddAppAsync(Worker.Pid);
        Assert.Contains("无需重复添加", bar.StatusText);
        Assert.Same(live, controller.CurrentScope(1));

        // 关闭包含子进程：真实热更新保留 2 个目标与排除项（无排除项时为空），只翻转开关。
        await bar.ToggleChildrenAsync();
        Assert.Contains("已关闭包含子进程", bar.StatusText);
        Assert.False(bar.IncludeChildren);
        var noChildren = controller.CurrentScope(1)!;
        Assert.False(noChildren.IncludeChildren);
        Assert.Equal(2, noChildren.Targets.Count);
        Assert.Equal(2, bar.Chips.Count);

        // 移除 chrome：只剩 worker 固定实例目标，保留“不含子进程”语义。
        await bar.RemoveAppAsync(chromeId);
        Assert.Contains("已移除目标", bar.StatusText);
        var remainingChip = Assert.Single(bar.Chips);
        Assert.Equal(Worker.Name, remainingChip.Name);
        Assert.Equal(AppIdentityFactory.Create(Worker.Name, Worker.Path), remainingChip.AppId);
        var remaining = controller.CurrentScope(1)!;
        var target = Assert.Single(remaining.Targets);
        Assert.Equal(Worker.Pid, target.Pid);
        Assert.False(remaining.IncludeChildren);

        // 会话已结束（控制器注销）：服务错误映射为可读失败文本，目标条保留最后已知范围供用户看到状态。
        controller.Unregister(1);
        await bar.AddAppAsync(Helper.Pid);
        Assert.StartsWith("失败：更新目标：", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("未在抓包", bar.StatusText);
        Assert.Single(bar.Chips);
        Assert.False(bar.IsUpdating);
    }

    [Fact]
    public async Task StatsWarning_FlagsHighUnattributedRatio_AndSummaryFailureIsReadable()
    {
        var ct = TestContext.Current.CancellationToken;

        // 未归属率 ≤10% 不告警；>10% 告警并与汇总提示合并；无包不告警。
        var healthy = new AttributionStatsDto(100, 95, 5, 90, 5, 0.05);
        Assert.Null(CaptureTargetsBarViewModel.ComposeWarning(healthy, []));
        var noisy = new AttributionStatsDto(100, 75, 25, 70, 5, 0.25);
        var warning = CaptureTargetsBarViewModel.ComposeWarning(noisy, ["会话内尚无归属数据。"]);
        Assert.NotNull(warning);
        Assert.Contains("未归属率偏高", warning);
        Assert.Contains("25/100", warning);
        Assert.Contains("会话内尚无归属数据。", warning);
        Assert.Null(CaptureTargetsBarViewModel.ComposeWarning(new AttributionStatsDto(0, 0, 0, 0, 0, 0), []));

        // 汇总读取失败（会话不存在）：只写可读警告，不抛异常、不伪造 Stats。
        var bus = new TypedAppEventBus();
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker } };
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var appCapture = new AppCaptureService(new ApplicationCatalogService(catalog), query, events: bus);
        var summary = new GetAppCaptureSummaryUseCase(appCapture, new UseCaseRunner());
        var bar = new CaptureTargetsBarViewModel(summary: summary, events: bus);
        var workerId = AppIdentityFactory.CreateForName("worker");
        await bus.PublishAsync(new CaptureScopeChanged(99, new AppCaptureScope([new AppCaptureTarget(workerId, Name: "worker")]), T0), ct);

        await bar.RefreshStatsAsync(ct);
        Assert.Null(bar.Stats);
        Assert.NotNull(bar.Warning);
        Assert.Contains("归属统计不可用", bar.Warning);
        Assert.Contains("找不到会话", bar.Warning);
        Assert.Contains("归属统计：等待抓包数据", bar.AttributionSummaryText);
    }

    [Fact]
    public async Task PickApps_GuardsIdle_MissingPicker_CancelAndErrors_ThenAppliesSelectionThroughHotUpdate()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, Worker, Helper } };
        var owners = new FakeOwners();
        var bus = new TypedAppEventBus();
        var controller = new CaptureScopeController();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var initial = new AppCaptureScope([new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Chrome.Pid, T0.UtcTicks, "pid:100")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        controller.Register(1, filter);
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var appCapture = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            scopes: controller,
            events: bus);
        var bar = new CaptureTargetsBarViewModel(new UpdateCaptureTargetsUseCase(appCapture, new UseCaseRunner()), events: bus);

        // 空闲（未抓包）：给出可读失败提示，不调用选择器。
        var invoked = false;
        bar.AttachPicker(_ =>
        {
            invoked = true;
            return Task.FromResult<AppCaptureSelection?>(null);
        });
        await bar.PickAppsAsync();
        Assert.Contains("没有进行中的按应用抓包会话", bar.StatusText);
        Assert.False(invoked);

        await bus.PublishAsync(new CaptureStateChanged(1, Capturing: true), ct);
        await bus.PublishAsync(new CaptureScopeChanged(1, initial, T0), ct);
        Assert.True(bar.IsActive);

        // 宿主未接入选择器：失败提示，不改范围。
        bar.AttachPicker(null);
        await bar.PickAppsAsync();
        Assert.Contains("未接入应用选择器", bar.StatusText);
        Assert.Same(initial, controller.CurrentScope(1));

        // 用户取消：目标未变更。
        bar.AttachPicker(_ => Task.FromResult<AppCaptureSelection?>(null));
        await bar.PickAppsAsync();
        Assert.Contains("已取消选择", bar.StatusText);
        Assert.Same(initial, controller.CurrentScope(1));

        // 选择器异常：可读失败提示，不进入更新、不清空范围。
        bar.AttachPicker(_ => Task.FromException<AppCaptureSelection?>(new InvalidOperationException("picker boom")));
        await bar.PickAppsAsync();
        Assert.StartsWith("失败：", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("应用选择器异常", bar.StatusText);
        Assert.Contains("picker boom", bar.StatusText);
        Assert.Same(initial, controller.CurrentScope(1));
        Assert.False(bar.IsUpdating);

        // 确认选择：worker 身份目标 + helper 排除项 + 含子进程 → 经用例真实热更新（替换整体范围）。
        var workerId = AppIdentityFactory.Create(Worker.Name, Worker.Path);
        bar.AttachPicker(_ => Task.FromResult<AppCaptureSelection?>(
            new AppCaptureSelection(AppIds: [workerId], ExcludeSelectors: ["helper"], IncludeChildren: true)));
        await bar.PickAppsAsync();
        Assert.Contains("已应用选择", bar.StatusText);
        Assert.Contains("已有包与序号不变", bar.StatusText);
        var chip = Assert.Single(bar.Chips);
        Assert.Equal(workerId, chip.AppId);
        Assert.False(chip.IsPinned);
        Assert.True(chip.IncludesFutureInstances);
        Assert.Empty(chip.Pids);
        Assert.True(bar.IncludeChildren);
        Assert.True(bar.IncludeFutureInstances);
        var live = controller.CurrentScope(1)!;
        Assert.Same(live, filter.Scope);
        var target = Assert.Single(live.Targets);
        Assert.Equal(workerId, target.AppId);
        Assert.False(target.IsPinned);
        Assert.True(live.IncludeChildren);
        var exclude = Assert.Single(live.Excludes!);
        Assert.Equal(AppIdentityFactory.CreateForName("helper"), exclude.AppId);
        Assert.False(exclude.IsPinned);

        // PickAppsCommand 走同一路径（AsyncCommand 包装）：切回 chrome 固定实例并关闭含子进程。
        bar.AttachPicker(_ => Task.FromResult<AppCaptureSelection?>(new AppCaptureSelection(Selectors: ["pid:100"])));
        await bar.PickAppsCommand.ExecuteAsync();
        Assert.Contains("已应用选择", bar.StatusText);
        var pinned = Assert.Single(bar.Chips);
        Assert.True(pinned.IsPinned);
        Assert.Equal([100], pinned.Pids);
        Assert.False(bar.IncludeChildren);
        Assert.False(bar.IncludeFutureInstances);
    }

    [Fact]
    public async Task FutureInstancesToggle_PinsCurrentInstancesAndRestoresIdentity_WithHotUpdate()
    {
        var ct = TestContext.Current.CancellationToken;
        var chromeCopy = new RunningProcessInfo(101, "chrome.exe", Chrome.Path, T0, 1);
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, chromeCopy, Worker, Helper } };
        var owners = new FakeOwners();
        var bus = new TypedAppEventBus();
        var controller = new CaptureScopeController();
        var chromeId = AppIdentityFactory.Create(Chrome.Name, Chrome.Path);
        var helperId = AppIdentityFactory.Create(Helper.Name, Helper.Path);
        var initial = new AppCaptureScope(
            [new AppCaptureTarget(chromeId, Chrome.Name, Chrome.Path, Label: "chrome")],
            IncludeChildren: true,
            Excludes: [new AppCaptureTarget(helperId, Name: "helper")]);
        var filter = new AppScopeFilter(initial, catalog, owners, TimeSpan.Zero, TimeSpan.Zero);
        controller.Register(1, filter);
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var appCapture = new AppCaptureService(
            new ApplicationCatalogService(catalog),
            query,
            clock: new FixedClock(T0),
            scopes: controller,
            events: bus);
        var bar = new CaptureTargetsBarViewModel(
            new UpdateCaptureTargetsUseCase(appCapture, new UseCaseRunner()),
            new GetAppCaptureSummaryUseCase(appCapture, new UseCaseRunner()),
            bus,
            capturableApps: new ListCapturableAppsUseCase(appCapture, new UseCaseRunner()));

        await bus.PublishAsync(new CaptureStateChanged(1, Capturing: true), ct);
        await bus.PublishAsync(new CaptureScopeChanged(1, initial, T0), ct);
        Assert.True(bar.IncludeFutureInstances);
        Assert.Equal("含未来实例：开", bar.FutureInstancesToggleText);

        // 关闭：身份目标按当前两个运行实例固定（PID 100/101），排除项与子进程开关保留。
        await bar.ToggleFutureInstancesAsync();
        Assert.Contains("已关闭含未来实例", bar.StatusText);
        Assert.False(bar.IncludeFutureInstances);
        Assert.Equal("含未来实例：关", bar.FutureInstancesToggleText);
        var pinned = Assert.Single(bar.Chips);
        Assert.True(pinned.IsPinned);
        Assert.Equal([100, 101], pinned.Pids);
        Assert.True(bar.IncludeChildren);
        var live = controller.CurrentScope(1)!;
        Assert.Same(live, filter.Scope);
        Assert.Equal([100, 101], live.Targets.Select(target => target.Pid!.Value).OrderBy(pid => pid));
        Assert.Equal(helperId, Assert.Single(live.Excludes!).AppId);
        Assert.True(live.IncludeChildren);

        // 开启：多个固定实例合并还原为单个身份目标（含未来新实例），排除项与子进程开关不变。
        await bar.ToggleFutureInstancesAsync();
        Assert.Contains("已开启含未来实例", bar.StatusText);
        Assert.True(bar.IncludeFutureInstances);
        var identity = Assert.Single(bar.Chips);
        Assert.False(identity.IsPinned);
        Assert.Empty(identity.Pids);
        var restored = controller.CurrentScope(1)!;
        Assert.Equal(chromeId, Assert.Single(restored.Targets).AppId);
        Assert.Null(Assert.Single(restored.Targets).Pid);
        Assert.Equal(helperId, Assert.Single(restored.Excludes!).AppId);
        Assert.True(restored.IncludeChildren);

        // chrome 实例全部退出：关闭开关整体拒绝，范围保持身份目标不变。
        catalog.Processes.RemoveAll(process => string.Equals(process.Name, "chrome.exe", StringComparison.Ordinal));
        await bar.ToggleFutureInstancesAsync();
        Assert.StartsWith("失败：", bar.StatusText, StringComparison.Ordinal);
        Assert.Contains("没有运行实例", bar.StatusText);
        Assert.True(bar.IncludeFutureInstances);
        Assert.Null(Assert.Single(controller.CurrentScope(1)!.Targets).Pid);
        Assert.False(bar.IsUpdating);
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
}
