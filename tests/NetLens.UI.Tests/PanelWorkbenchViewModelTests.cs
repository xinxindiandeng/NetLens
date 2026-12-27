namespace NetLens.UI.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Workspaces;
using NetLens.UI;
using Xunit;

/// <summary>面板工作台视图模型测试（23 面板清单与排序、能力门控、布局记忆落盘、日志筛选与事件码）。</summary>
public sealed class PanelWorkbenchViewModelTests
{
    [Fact]
    public void Catalog_RegistersTwentyThreePanelsInSevenGroups_OrderedByGroupThenOrder()
    {
        var registry = WorkspacePanelCatalog.CreateRegistry();
        var panels = registry.All;

        Assert.Equal(23, panels.Count);
        Assert.Equal(23, panels.Select(static panel => panel.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(7, panels.Select(static panel => panel.Group).Distinct().Count());
        Assert.Equal(panels.OrderBy(static panel => panel.Group).ThenBy(static panel => panel.Order).ThenBy(static panel => panel.Id, StringComparer.Ordinal).Select(static panel => panel.Id), panels.Select(static panel => panel.Id));

        Assert.Equal("detail", panels[0].Id);
        Assert.Equal(WorkspacePanelGroup.Inspect, panels[0].Group);
        Assert.Equal("packet", panels[1].Id);
        Assert.Equal("home", panels[^1].Id);
        Assert.Equal(WorkspacePanelGroup.System, panels[^1].Group);
        Assert.All(panels, static panel => Assert.Equal(WorkspacePanelPlacement.Dock, panel.Placement));
    }

    [Fact]
    public void ViewModel_ExposesPanelsAndStatusText()
    {
        var harness = new Harness();

        Assert.Equal(23, harness.Vm.Panels.Count);
        Assert.Contains("23 个面板", harness.Vm.StatusText, StringComparison.Ordinal);
        Assert.Equal(WorkspacePanelGroup.Analyze, harness.Vm.Find("stats")!.Group);
        Assert.Null(harness.Vm.Find("no-such-panel"));
    }

    [Fact]
    public void Resolve_AppliesSelectionModuleAndCapabilityGates()
    {
        var harness = new Harness();

        Assert.Equal(WorkspacePanelAvailability.RequiresSelection, harness.Vm.Resolve("detail", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("detail", hasSelection: true));
        Assert.Equal(WorkspacePanelAvailability.RequiresSelection, harness.Vm.Resolve("packet", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("packet", hasSelection: true));

        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("stats", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("compare", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("log", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("toolbox", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("decoder", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("home", hasSelection: false));

        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("knowledge", hasSelection: false));
        Assert.Equal("knowledge", harness.Vm.Find("knowledge")!.ModuleId);
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("analysis", hasSelection: false));
        Assert.Equal("ai", harness.Vm.Find("analysis")!.ModuleId);
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("composer", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("http-composer", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("intercept", hasSelection: true));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("modifier", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("responder", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("redirect", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("api", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("mcp", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("update", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("ai", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("webhook", hasSelection: false));
        Assert.Equal(WorkspacePanelAvailability.Available, harness.Vm.Resolve("forwarder", hasSelection: false));

        Assert.Equal(WorkspacePanelAvailability.Hidden, harness.Vm.Resolve("no-such-panel", hasSelection: true));
    }

    [Fact]
    public void Resolve_MissingModule_ReportsRequiresModule()
    {
        var registry = new WorkspacePanelRegistry(
        [
            new WorkspacePanelDescriptor("lazy", "懒加载面板", "cube", 10, WorkspacePanelGroup.Inspect, "module-not-loaded", null, WorkspacePanelPlacement.Dock, MobileAvailable: false),
        ]);
        var store = new InMemoryWorkspacePanelStateStore();
        var logs = new RingBufferLogSink(128, LogLevel.Debug);
        var layout = new WorkspaceLayoutService(store, logs, SystemClock.Instance);
        var vm = new PanelWorkbenchViewModel(registry, layout, logs, logs, SystemClock.Instance);

        Assert.Equal(WorkspacePanelAvailability.RequiresModule, vm.Resolve("lazy", hasSelection: true));
        Assert.Contains("module-not-loaded", PanelWorkbenchViewModel.DescribeUnavailable(registry.All[0], WorkspacePanelAvailability.RequiresModule), StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_PersistsVisibilityActivePanelAndCollapsedGroups()
    {
        var harness = new Harness();
        var changed = 0;
        harness.Vm.Layout.Changed += (_, _) => changed++;

        Assert.True(harness.Vm.IsPanelVisible("stats"));
        Assert.True(harness.Vm.SetPanelVisible("stats", visible: false));
        Assert.False(harness.Vm.IsPanelVisible("stats"));
        Assert.True(harness.Vm.IsPanelVisible("log"));
        Assert.DoesNotContain("stats", harness.Store.Current.VisiblePanelIds);
        Assert.Contains("log", harness.Store.Current.VisiblePanelIds);
        Assert.False(harness.Vm.SetPanelVisible("stats", visible: false));

        harness.Vm.ActivePanelId = "compare";
        Assert.Equal("compare", harness.Vm.ActivePanelId);
        Assert.Equal("compare", harness.Store.Current.ActivePanelId);

        Assert.False(harness.Vm.IsGroupCollapsed(WorkspacePanelGroup.Analyze));
        Assert.True(harness.Vm.SetGroupCollapsed(WorkspacePanelGroup.Analyze, collapsed: true));
        Assert.True(harness.Vm.IsGroupCollapsed(WorkspacePanelGroup.Analyze));
        Assert.False(harness.Vm.IsGroupCollapsed(WorkspacePanelGroup.Service));
        Assert.Equal(3, changed);
        Assert.True(harness.Store.SaveCount >= 3);

        // 新服务实例从同一存储读回记忆
        var reloaded = new PanelWorkbenchViewModel(
            WorkspacePanelCatalog.CreateRegistry(),
            new WorkspaceLayoutService(harness.Store),
            new RingBufferLogSink(128, LogLevel.Debug),
            new RingBufferLogSink(128, LogLevel.Debug),
            SystemClock.Instance);
        Assert.False(reloaded.IsPanelVisible("stats"));
        Assert.Equal("compare", reloaded.ActivePanelId);
        Assert.True(reloaded.IsGroupCollapsed(WorkspacePanelGroup.Analyze));
    }

    [Fact]
    public void ReportEvents_WriteWksEventCodes_AndSnapshotFiltersThem()
    {
        var harness = new Harness();
        var stats = harness.Vm.Find("stats")!;
        var webhook = harness.Vm.Find("webhook")!;

        harness.Vm.ReportPanelSwitched(stats, harness.Vm.Resolve(stats.Id, hasSelection: false));
        harness.Vm.ReportPanelUnavailable(webhook, WorkspacePanelAvailability.RequiresModule);

        Assert.Equal(2, harness.Vm.LogCount);

        var all = harness.Vm.SnapshotLogs(minLevel: LogLevel.Debug);
        Assert.Collection(
            all,
            entry =>
            {
                Assert.Equal(LogEvents.WorkspacePanelSwitched, entry.EventId);
                Assert.Equal(LogLevel.Debug, entry.Level);
                Assert.Equal("NetLens.UI.Panels", entry.Category);
                Assert.Contains("stats", entry.Message, StringComparison.Ordinal);
                Assert.Contains("可用", entry.Message, StringComparison.Ordinal);
            },
            entry =>
            {
                Assert.Equal(LogEvents.WorkspacePanelUnavailable, entry.EventId);
                Assert.Equal(LogLevel.Warn, entry.Level);
                Assert.Contains("webhook", entry.Message, StringComparison.Ordinal);
                Assert.Contains("模块未加载", entry.Message, StringComparison.Ordinal);
            });

        var warnings = harness.Vm.SnapshotLogs(minLevel: LogLevel.Warn);
        Assert.Single(warnings);
        Assert.Equal(LogEvents.WorkspacePanelUnavailable, warnings[0].EventId);

        var bySourcePrefix = harness.Vm.SnapshotLogs(source: "WKS-2002");
        Assert.Single(bySourcePrefix);
        var byCategory = harness.Vm.SnapshotLogs(source: "Panels");
        Assert.Equal(2, byCategory.Count);
        Assert.Empty(harness.Vm.SnapshotLogs(source: "CAP"));

        var byKeyword = harness.Vm.SnapshotLogs(search: "webhook");
        Assert.Single(byKeyword);
        var byKeywordCaseInsensitive = harness.Vm.SnapshotLogs(search: "WKS-1001");
        Assert.Single(byKeywordCaseInsensitive);
        Assert.Single(harness.Vm.SnapshotLogs(max: 1));
    }

    [Fact]
    public void AvailabilityLabelsAndDescriptions_CoverAllStates()
    {
        var panel = WorkspacePanelCatalog.CreateRegistry().Find("stats")!;

        Assert.Equal("可用", PanelWorkbenchViewModel.AvailabilityLabel(WorkspacePanelAvailability.Available));
        Assert.Equal("需选中", PanelWorkbenchViewModel.AvailabilityLabel(WorkspacePanelAvailability.RequiresSelection));
        Assert.Equal("能力未启用", PanelWorkbenchViewModel.AvailabilityLabel(WorkspacePanelAvailability.RequiresCapability));
        Assert.Equal("模块未加载", PanelWorkbenchViewModel.AvailabilityLabel(WorkspacePanelAvailability.RequiresModule));
        Assert.Equal("已隐藏", PanelWorkbenchViewModel.AvailabilityLabel(WorkspacePanelAvailability.Hidden));

        Assert.Equal(string.Empty, PanelWorkbenchViewModel.DescribeUnavailable(panel, WorkspacePanelAvailability.Available));
        Assert.Contains("先选中", PanelWorkbenchViewModel.DescribeUnavailable(panel, WorkspacePanelAvailability.RequiresSelection), StringComparison.Ordinal);
        Assert.Contains("stats", PanelWorkbenchViewModel.DescribeUnavailable(panel, WorkspacePanelAvailability.RequiresCapability), StringComparison.Ordinal);
        Assert.Contains("隐藏", PanelWorkbenchViewModel.DescribeUnavailable(panel, WorkspacePanelAvailability.Hidden), StringComparison.Ordinal);
    }

    private sealed class Harness
    {
        public Harness()
        {
            Store = new InMemoryWorkspacePanelStateStore();
            Logs = new RingBufferLogSink(256, LogLevel.Debug);
            Layout = new WorkspaceLayoutService(Store, Logs, SystemClock.Instance);
            Vm = new PanelWorkbenchViewModel(WorkspacePanelCatalog.CreateRegistry(), Layout, Logs, Logs, SystemClock.Instance);
        }

        public InMemoryWorkspacePanelStateStore Store { get; }

        public RingBufferLogSink Logs { get; }

        public WorkspaceLayoutService Layout { get; }

        public PanelWorkbenchViewModel Vm { get; }
    }
}
