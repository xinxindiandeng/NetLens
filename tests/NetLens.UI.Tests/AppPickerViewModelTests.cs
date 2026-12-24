namespace NetLens.UI.Tests;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using NetLens.Modules.Storage;
using NetLens.Services.Applications;
using NetLens.Services.Query;
using NetLens.UI;
using Xunit;

/// <summary>
/// 应用选择器视图模型测试（§21.7.1）：候选聚合与系统应用过滤、勾选跨搜索/刷新保留、
/// 身份目标与固定实例目标生成、确认校验（空选择 / 排除冲突）与 <see cref="AppCaptureSelection"/> 组装、
/// 过滤说明与目录不可用降级、组合根装配。
/// </summary>
public sealed class AppPickerViewModelTests
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private static readonly RunningProcessInfo Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo ChromeSecond = new(101, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", T0, 1);
    private static readonly RunningProcessInfo Worker = new(150, "worker.exe", @"C:\Apps\worker.exe", T0, 100);
    private static readonly RunningProcessInfo Helper = new(160, "helper.exe", @"C:\Apps\helper.exe", T0, 150);
    private static readonly RunningProcessInfo Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe", T0, 1);

    [Fact]
    public async Task Refresh_GroupsInstances_SupportsSystemFilter_AndPreservesSelectionAcrossSearch()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Worker, Helper, Notepad } };
        var picker = CreatePicker(catalog);

        // 1) 默认不显示系统应用；同一 AppId 的多开实例合并为一个候选（实例数 2，PID 升序）。
        await picker.RefreshAsync(ct);
        Assert.True(picker.IsAvailable);
        Assert.Null(picker.UnavailableReason);
        Assert.True(picker.HasApps);
        Assert.Equal(["chrome", "helper", "worker"], picker.Apps.Select(app => app.Name));
        var chrome = picker.Apps[0];
        Assert.Equal(AppIdentityFactory.Create(Chrome.Name, Chrome.Path), chrome.AppId);
        Assert.Equal(2, chrome.InstanceCount);
        Assert.Equal([100, 101], chrome.Instances.Select(instance => instance.Pid));
        Assert.Contains("2 个实例", chrome.InstanceText);
        Assert.Contains("100", chrome.InstanceText);
        Assert.Contains("101", chrome.InstanceText);
        Assert.Equal(Chrome.Path, chrome.Path);
        Assert.Equal(Chrome.Path, chrome.PathText);
        Assert.False(chrome.IsSystem);
        Assert.Equal(string.Empty, chrome.SystemLabel);

        // 2) 含系统应用：经用例 IncludeSystem 查询后出现系统目录应用并带“系统”标签。
        picker.IncludeSystem = true;
        await picker.RefreshAsync(ct);
        var notepad = picker.Apps.Single(app => app.Name == "notepad");
        Assert.True(notepad.IsSystem);
        Assert.Equal("系统", notepad.SystemLabel);
        chrome = picker.Apps.Single(app => app.Name == "chrome");

        // 3) 勾选 chrome（身份目标：Pid 为空、非固定实例、含未来新实例）。
        picker.ToggleSelectCommand.Execute(chrome);
        Assert.True(chrome.IsSelected);
        Assert.Contains(chrome.AppId, picker.SelectedAppIds);
        Assert.Equal(1, picker.SelectedCount);
        Assert.True(picker.HasSelection);
        Assert.True(picker.CanConfirm);
        Assert.Equal("已选 1 个应用", picker.SelectionSummary);
        var identityTarget = Assert.Single(picker.SelectedTargets);
        Assert.Equal(chrome.AppId, identityTarget.AppId);
        Assert.Equal("chrome", identityTarget.Name);
        Assert.Null(identityTarget.Pid);
        Assert.Null(identityTarget.StartTimeUtcTicks);
        Assert.Equal("chrome", identityTarget.Label);
        Assert.False(identityTarget.IsPinned);

        // 4) 搜索过滤只显示 worker，但勾选集合跨搜索保留（再清空搜索后 chrome 仍为已选）。
        picker.Search = "worker";
        await picker.RefreshAsync(ct);
        var worker = Assert.Single(picker.Apps);
        Assert.Equal("worker", worker.Name);
        Assert.False(worker.IsSelected);
        Assert.Contains(chrome.AppId, picker.SelectedAppIds);
        Assert.Equal(1, picker.SelectedCount);
        Assert.Equal(chrome.AppId, Assert.Single(picker.SelectedTargets).AppId);
        Assert.Equal("已选 1 个应用", picker.SelectionSummary);

        // 5) 再勾选 worker；SelectWindowCommand 仅保留参数应用（清空其他选择）。
        picker.ToggleSelectCommand.Execute(worker);
        Assert.Equal(2, picker.SelectedCount);
        picker.SelectWindowCommand.Execute(worker);
        Assert.Equal(1, picker.SelectedCount);
        Assert.Contains(worker.AppId, picker.SelectedAppIds);
        Assert.DoesNotContain(chrome.AppId, picker.SelectedAppIds);
        Assert.True(worker.IsSelected);
        Assert.Equal(worker.AppId, Assert.Single(picker.SelectedTargets).AppId);

        // 6) ClearCommand 清空选择；重复执行幂等。
        picker.ClearCommand.Execute(null);
        Assert.Equal(0, picker.SelectedCount);
        Assert.False(picker.HasSelection);
        Assert.False(picker.CanConfirm);
        Assert.Empty(picker.SelectedTargets);
        Assert.Equal("尚未选择应用", picker.SelectionSummary);
        picker.ClearCommand.Execute(null);
        Assert.Equal(0, picker.SelectedCount);
    }

    [Fact]
    public async Task SelectedTargets_WithoutFutureInstances_PinsRunningInstances()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Worker } };
        var picker = CreatePicker(catalog);
        await picker.RefreshAsync(ct);
        var chrome = picker.Apps.Single(app => app.Name == "chrome");
        picker.ToggleSelect(chrome);

        picker.IncludeFutureInstances = false;
        var targets = picker.SelectedTargets;
        Assert.Equal(2, targets.Count);
        Assert.All(targets, target =>
        {
            Assert.Equal(chrome.AppId, target.AppId);
            Assert.True(target.IsPinned);
            Assert.NotNull(target.Pid);
        });
        Assert.Equal([100, 101], targets.Select(target => target.Pid!.Value));
        Assert.Equal(["pid:100", "pid:101"], targets.Select(target => target.Label));
        var first = targets[0];
        Assert.Equal("chrome.exe", first.Name);
        Assert.Equal(Chrome.Path, first.Path);
        Assert.Null(first.StartTimeUtcTicks);
    }

    [Fact]
    public async Task TryConfirm_BuildsSelection_ValidatesEmptyAndExcludeConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new FakeApplicationsCatalog { Processes = { Chrome, ChromeSecond, Worker, Helper } };
        var picker = CreatePicker(catalog);
        await picker.RefreshAsync(ct);
        var chrome = picker.Apps.Single(app => app.Name == "chrome");
        var helper = picker.Apps.Single(app => app.Name == "helper");

        // 1) 未选应用：确认失败并给出可读原因，不触发 Confirmed 事件。
        AppCaptureSelection? confirmed = null;
        picker.Confirmed += (_, selection) => confirmed = selection;
        Assert.False(picker.TryConfirm(out var empty));
        Assert.Null(empty);
        Assert.Contains("请至少选择一个应用", picker.StatusText);
        picker.ConfirmCommand.Execute(null);
        Assert.Null(confirmed);

        // 2) 身份目标 + 排除列表：已知 AppId 记为排除应用，其他词条记为排除选择器。
        picker.ToggleSelect(chrome);
        picker.IncludeChildren = true;
        picker.ExcludeText = $"{helper.AppId}, pid:999, {helper.AppId}";
        Assert.True(picker.TryConfirm(out var identity));
        Assert.NotNull(identity);
        Assert.Equal([chrome.AppId], identity!.AppIds!);
        Assert.Null(identity.Selectors);
        Assert.Equal([helper.AppId], identity.ExcludeAppIds!);
        Assert.Equal(["pid:999"], identity.ExcludeSelectors!);
        Assert.True(identity.IncludeChildren);

        // 3) 不含未来新实例：改为固定实例选择器（每个运行实例一个 pid:<PID>）。
        picker.IncludeFutureInstances = false;
        picker.ExcludeText = string.Empty;
        picker.ConfirmCommand.Execute(null);
        Assert.NotNull(confirmed);
        Assert.Equal(["pid:100", "pid:101"], confirmed!.Selectors!);
        Assert.Null(confirmed.AppIds);
        Assert.Null(confirmed.ExcludeSelectors);
        Assert.Null(confirmed.ExcludeAppIds);
        Assert.True(confirmed.IncludeChildren);

        // 4) 排除列表与已选应用 AppId 冲突：确认失败并提示，不覆盖上一次成功结果。
        picker.ExcludeText = chrome.AppId;
        Assert.False(picker.TryConfirm(out var conflict));
        Assert.Null(conflict);
        Assert.Contains("排除列表与已选应用冲突", picker.StatusText);
        Assert.Contains("chrome", picker.StatusText);

        // 5) 解析排除词条：中英文分隔符与换行、去空白与去重。
        picker.ExcludeText = "a, b；c；d\n e \r\na";
        Assert.Equal(["a", "b", "c", "d", "e"], AppPickerViewModel.ParseExcludeTokens(picker.ExcludeText));
        Assert.Empty(AppPickerViewModel.ParseExcludeTokens("   "));
    }

    [Fact]
    public async Task UnavailableCatalog_AndMissingUseCase_DegradeReadably()
    {
        var ct = TestContext.Current.CancellationToken;

        // 目录不可用：返回 Available=false 的列表，选择器显示原因而非抛异常。
        var unavailable = new FakeApplicationsCatalog { Available = false, Reason = "仅支持 Windows" };
        var picker = CreatePicker(unavailable);
        await picker.RefreshAsync(ct);
        Assert.False(picker.IsAvailable);
        Assert.Equal("仅支持 Windows", picker.UnavailableReason);
        Assert.Empty(picker.Apps);
        Assert.Contains("应用候选不可用", picker.StatusText);
        Assert.Contains("仅支持 Windows", picker.StatusText);

        // 宿主未接入用例：刷新给出可读失败提示，不抛异常。
        var bare = new AppPickerViewModel();
        await bare.RefreshAsync(ct);
        Assert.StartsWith("失败：", bare.StatusText, StringComparison.Ordinal);
        Assert.Contains("未接入应用候选用例", bare.StatusText);
        await bare.SearchCommand.ExecuteAsync();
        Assert.StartsWith("失败：", bare.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WindowFields_DriveFilter_Display_Reset_AndCompositionWiring()
    {
        var ct = TestContext.Current.CancellationToken;
        var chrome = Chrome with { HasWindow = true, IsElevated = true, Publisher = "Google LLC" };
        var helper = Helper with { HasWindow = true };
        var catalog = new FakeApplicationsCatalog { Processes = { chrome, Worker, helper } };
        var picker = CreatePicker(catalog);
        await picker.RefreshAsync(ct);

        // 1) 默认显示全部候选；发布者 / 窗口 / 提升态投影到条目文案。
        Assert.Null(picker.FilterNote);
        Assert.Equal(["chrome", "helper", "worker"], picker.Apps.Select(app => app.Name));
        var chromeVm = picker.Apps.Single(app => app.Name == "chrome");
        Assert.Equal("Google LLC", chromeVm.Publisher);
        Assert.Equal("发布者：Google LLC", chromeVm.PublisherText);
        Assert.True(chromeVm.HasWindow);
        Assert.Equal("有窗口", chromeVm.WindowLabel);
        Assert.True(chromeVm.IsElevated);
        Assert.Equal("管理员", chromeVm.ElevationLabel);
        var workerVm = picker.Apps.Single(app => app.Name == "worker");
        Assert.Null(workerVm.Publisher);
        Assert.Equal("发布者未知", workerVm.PublisherText);
        Assert.False(workerVm.HasWindow);
        Assert.Equal("无窗口", workerVm.WindowLabel);
        Assert.False(workerVm.IsElevated);
        Assert.Equal(string.Empty, workerVm.ElevationLabel);

        // 2) 仅前台窗口：经用例 OnlyWithWindow 过滤（刷新后生效），只保留有可见顶层窗口的应用并给出近似说明。
        picker.OnlyWithWindow = true;
        Assert.NotNull(picker.FilterNote);
        Assert.Contains("是否有可见顶层窗口", picker.FilterNote);
        Assert.Contains("不读取窗口标题与前台焦点", picker.FilterNote);
        await picker.RefreshAsync(ct);
        Assert.Equal(["chrome", "helper"], picker.Apps.Select(app => app.Name));
        Assert.Contains("共 2 个应用", picker.StatusText);
        picker.OnlyWithWindow = false;
        Assert.Null(picker.FilterNote);
        await picker.RefreshAsync(ct);
        Assert.Equal(3, picker.Apps.Count);

        // 3) 含后台应用关闭：本地按窗口字段过滤（不重新查询），勾选态与生成目标跨过滤保留。
        var workerAgain = picker.Apps.Single(app => app.Name == "worker");
        picker.ToggleSelect(workerAgain);
        picker.IncludeBackground = false;
        Assert.NotNull(picker.FilterNote);
        Assert.Equal(["chrome", "helper"], picker.Apps.Select(app => app.Name));
        Assert.Contains("共 2 个应用", picker.StatusText);
        Assert.Contains(workerAgain.AppId, picker.SelectedAppIds);
        Assert.Equal(workerAgain.AppId, Assert.Single(picker.SelectedTargets).AppId);
        Assert.False(picker.Apps.Single(app => app.Name == "chrome").IsSelected);
        picker.IncludeBackground = true;
        Assert.Null(picker.FilterNote);
        Assert.Equal(3, picker.Apps.Count);
        Assert.True(picker.Apps.Single(app => app.Name == "worker").IsSelected);

        // 4) Reset：清空选择 / 搜索 / 排除文本 / 选项，恢复默认并提示加载中。
        picker.Search = "chrome";
        picker.ExcludeText = "helper";
        picker.IncludeChildren = true;
        picker.IncludeFutureInstances = false;
        picker.Reset();
        Assert.Equal(0, picker.SelectedCount);
        Assert.Empty(picker.Apps);
        Assert.Equal(string.Empty, picker.Search);
        Assert.Equal(string.Empty, picker.ExcludeText);
        Assert.False(picker.IncludeChildren);
        Assert.True(picker.IncludeFutureInstances);
        Assert.True(picker.IncludeBackground);
        Assert.False(picker.IncludeSystem);
        Assert.False(picker.OnlyWithWindow);
        Assert.Null(picker.FilterNote);
        Assert.Equal("加载应用列表中…", picker.StatusText);

        // 5) 组合根：选择器单例与外壳持有同一实例，可解析且与目标条装配一致。
        var temp = Path.Combine(Path.GetTempPath(), "netlens-picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var resolved = graph.Get<AppPickerViewModel>();
            Assert.NotNull(resolved);
            Assert.Same(resolved, graph.Get<ShellViewModel>().Picker);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static AppPickerViewModel CreatePicker(IApplicationCatalog catalog)
    {
        var query = new TrafficQueryService(new InMemorySessionStore(), new DissectorPipeline(DissectionModule.CreateDefaultRegistry()));
        var service = new AppCaptureService(new ApplicationCatalogService(catalog), query);
        var useCase = new ListCapturableAppsUseCase(service, new UseCaseRunner());
        return new AppPickerViewModel(useCase);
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
}
