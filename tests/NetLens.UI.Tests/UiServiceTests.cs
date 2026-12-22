namespace NetLens.UI.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Workspaces;
using NetLens.UI;
using NetLens.UI.Services;
using Xunit;

/// <summary>界面服务测试（UI 规范 §30.3/§30.4）：聚合装配、导航、通知去重、快捷键冲突、本地化、忙碌嵌套。</summary>
public sealed class UiServiceTests
{
    [Fact]
    public void Composition_RegistersAllUiServices()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-ui-services-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var ui = graph.Get<UiServices>();
            Assert.NotNull(ui.Dispatcher);
            Assert.NotNull(ui.Navigation);
            Assert.NotNull(ui.Dialogs);
            Assert.NotNull(ui.Notifications);
            Assert.NotNull(ui.Busy);
            Assert.NotNull(ui.Theme);
            Assert.NotNull(ui.Panels);
            Assert.NotNull(ui.Clipboard);
            Assert.NotNull(ui.Files);
            Assert.NotNull(ui.Shortcuts);
            Assert.NotNull(ui.Localization);
            Assert.NotNull(ui.Overlays);
            Assert.NotNull(ui.Errors);
            Assert.Same(graph.Get<INavigationService>(), ui.Navigation);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // SQLite 连接延迟释放时清理失败不影响断言。
            }
        }
    }

    [Fact]
    public void Navigation_NavigatesBackAndIgnoresSamePage()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-ui-nav-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var shell = graph.Get<ShellViewModel>();
            var navigation = graph.Get<INavigationService>();

            Assert.Equal(ShellPage.Nic, navigation.Current);
            Assert.False(navigation.Navigate(ShellPage.Nic));

            Assert.True(navigation.Navigate(ShellPage.Toolbox));
            Assert.Equal(ShellPage.Toolbox, shell.Page);
            Assert.Equal(ShellPage.Toolbox, navigation.Current);

            Assert.True(navigation.GoBack());
            Assert.Equal(ShellPage.Nic, shell.Page);
            Assert.False(navigation.GoBack());
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // 同上。
            }
        }
    }

    [Fact]
    public void Notifications_DedupeByCodeAndMessage()
    {
        var notifications = new NotificationService(new InlineDispatcher());
        var raised = 0;
        notifications.Notified += (_, _) => raised++;

        notifications.Show(UiNotificationLevel.Warning, "UI-2001", "导航目标缺失");
        notifications.Show(UiNotificationLevel.Warning, "UI-2001", "导航目标缺失");
        notifications.Show(UiNotificationLevel.Error, "UI-3001", "导航目标缺失");

        Assert.Equal(2, notifications.History.Count);
        Assert.Equal(2, raised);

        notifications.Dismiss("UI-2001");
        Assert.Single(notifications.History);
        Assert.Equal("UI-3001", notifications.History[0].Code);
    }

    [Fact]
    public void Shortcuts_ReportConflictingGestures()
    {
        var shortcuts = new ShortcutService();
        shortcuts.Register(new UiShortcutBinding("Ctrl+F", "查找"));
        shortcuts.Register(new UiShortcutBinding("ctrl+f", "过滤"));
        shortcuts.Register(new UiShortcutBinding("Ctrl+O", "导入"));

        var conflict = Assert.Single(shortcuts.Validate());
        Assert.Equal("Ctrl+F", conflict.Gesture);
        Assert.Equal(2, conflict.Commands.Count);
    }

    [Fact]
    public void Shortcuts_IgnoreIdenticalDuplicateBindings()
    {
        // 每个详情坞各登记一次 Ctrl+F / F3 / Esc，不应被当成手势冲突
        var shortcuts = new ShortcutService();
        shortcuts.Register(new UiShortcutBinding("Ctrl+F", "详情·查找字节"));
        shortcuts.Register(new UiShortcutBinding("Ctrl+F", "详情·查找字节"));
        shortcuts.Register(new UiShortcutBinding("Ctrl+F", "详情·查找字节"));

        Assert.Single(shortcuts.Bindings);
        Assert.Empty(shortcuts.Validate());
    }

    [Fact]
    public async Task Localization_SwitchesCultureAndFallsBackToKey()
    {
        var localization = new LocalizationService();
        Assert.Equal("zh-Hans", localization.Culture);
        Assert.Contains("NetLens", localization["app.title"]);

        await localization.SwitchAsync("en");
        Assert.Equal("en", localization.Culture);
        Assert.Equal("Ready", localization["status.ready"]);

        await localization.SwitchAsync("fr");
        Assert.Equal("en", localization.Culture);
        Assert.Equal("missing.key", localization["missing.key"]);
    }

    [Fact]
    public void Busy_IsNestedAndClampsPercent()
    {
        var busy = new ShellBusyService();
        using var first = busy.Begin("导入抓包");
        using var second = busy.Begin("重建索引");
        Assert.True(busy.IsBusy);

        busy.Report(150);
        Assert.Equal(100, busy.Percent);

        first.Dispose();
        Assert.True(busy.IsBusy);
        second.Dispose();
        Assert.False(busy.IsBusy);
        Assert.Equal(0, busy.Percent);
    }

    [Fact]
    public void Panels_RegisterOverwritesAndToggleRaisesChanged()
    {
        var panels = new PanelService();
        var changed = 0;
        panels.Changed += (_, _) => changed++;

        panels.Register(new UiPanelDescriptor("workbench.app.req", "请求列表", "应用工作台"));
        panels.Register(new UiPanelDescriptor("workbench.app.stats", "统计分析", "应用工作台"));
        panels.Register(new UiPanelDescriptor("workbench.app.req", "请求列表", "应用工作台"));
        Assert.Equal(2, panels.Panels.Count);
        Assert.Equal(3, changed);

        Assert.False(panels.SetVisible("workbench.missing", false));
        Assert.True(panels.SetVisible("workbench.app.req", false));
        Assert.False(panels.SetVisible("workbench.app.req", false));
        Assert.Equal(4, changed);
        Assert.False(panels.Panels.Single(item => item.Id == "workbench.app.req").Visible);
    }

    [Fact]
    public void DockSplitter_ResizeWidth_ShrinksOnRightDragAndClampsBothEnds()
    {
        // 分隔条拖动：指针右移让坞变窄，左移变宽；两头都夹住（坞 ≥200、主区 ≥320）。
        Assert.Equal(274, DockSplitterBar.ResizeWidth(274, 0, 1200));
        Assert.Equal(230, DockSplitterBar.ResizeWidth(274, 44, 1200));
        Assert.Equal(380, DockSplitterBar.ResizeWidth(274, -106, 1200));
        Assert.Equal(DockSplitterBar.MinDockWidth, DockSplitterBar.ResizeWidth(274, 9999, 1200));
        Assert.Equal(1200 - DockSplitterBar.MinMainWidth, DockSplitterBar.ResizeWidth(274, -9999, 1200));
        // 窄窗口时上限不回退到下限以下（否则夹取区间反了）。
        Assert.Equal(DockSplitterBar.MinDockWidth, DockSplitterBar.ResizeWidth(274, -9999, 300));
    }

    [Fact]
    public void PanelService_UsesKernelLayoutMemory_ForVisibilityAndDockWidth()
    {
        // 面板显隐与坞宽上收 Kernel：注册时按布局记忆恢复、切换时写回，坞宽取整并夹到 200–720。
        var store = new InMemoryWorkspacePanelStateStore();
        var layout = new WorkspaceLayoutService(store);
        var panels = new PanelService(layout);
        Assert.Equal(WorkspaceLayoutDefaults.DefaultDockWidth, panels.DockWidth);

        panels.Register(new UiPanelDescriptor("workbench.app.req", "请求列表", "应用工作台"));
        panels.Register(new UiPanelDescriptor("workbench.app.dock", "详情坞", "应用工作台"));
        Assert.True(panels.Panels.All(item => item.Visible));

        Assert.True(panels.SetVisible("workbench.app.req", false));
        Assert.False(layout.IsPanelVisible("workbench.app.req"));
        Assert.True(layout.IsPanelVisible("workbench.app.dock"));

        // 模拟重启：同一布局存储新建 PanelService，注册时按记忆恢复
        var reopened = new PanelService(new WorkspaceLayoutService(store));
        reopened.Register(new UiPanelDescriptor("workbench.app.req", "请求列表", "应用工作台"));
        reopened.Register(new UiPanelDescriptor("workbench.app.dock", "详情坞", "应用工作台"));
        Assert.False(reopened.Panels.Single(item => item.Id == "workbench.app.req").Visible);
        Assert.True(reopened.Panels.Single(item => item.Id == "workbench.app.dock").Visible);

        panels.DockWidth = 318.4;
        Assert.Equal(318, layout.DockWidth);
        Assert.Equal(318, store.Current.PanelWidths[WorkspaceLayoutDefaults.DockWidthKey]);
        panels.DockWidth = 9999;
        Assert.Equal(WorkspaceLayoutDefaults.MaxDockWidth, layout.DockWidth);
        panels.DockWidth = 10;
        Assert.Equal(WorkspaceLayoutDefaults.MinDockWidth, layout.DockWidth);

        // 激活面板 / 分组折叠 / 筛选预设同样落在布局状态
        layout.ActivePanelId = "detail";
        Assert.True(layout.SetGroupCollapsed(WorkspacePanelGroup.Modify, true));
        Assert.False(layout.SetGroupCollapsed(WorkspacePanelGroup.Modify, true));
        layout.FilterPresetId = "web";
        Assert.Equal("detail", store.Current.ActivePanelId);
        Assert.True(store.Current.CollapsedGroups["Modify"]);
        Assert.Equal("web", store.Current.FilterPresetId);
    }

    [Fact]
    public async Task WorkspaceLayout_JsonStore_RoundTripsAndRecoversFromCorruption()
    {
        // 布局落盘：去抖 500ms（测试传 0 立即写）、原子写、缺失回默认、坏文件备份 .bad 并记 WKS-2001。
        var ct = TestContext.Current.CancellationToken;
        var dir = Path.Combine(Path.GetTempPath(), $"netlens-layout-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config", "workspace.json");
            var log = new RecordingLogSink();
            using (var store = new JsonWorkspacePanelStateStore(path, log, debounce: TimeSpan.Zero))
            {
                Assert.Equal(WorkspaceLayoutState.Default, await store.LoadAsync(ct));
                var service = new WorkspaceLayoutService(store);
                service.Track("detail");
                service.Track("packet");
                service.SetPanelVisible("packet", false);
                service.DockWidth = 356.7;
                service.ActivePanelId = "detail";
                service.SetGroupCollapsed(WorkspacePanelGroup.Service, true);
                await service.FlushAsync(ct);
            }

            Assert.True(File.Exists(path));
            var reloaded = new WorkspaceLayoutService(new JsonWorkspacePanelStateStore(path, log, debounce: TimeSpan.Zero));
            Assert.Equal(357, reloaded.DockWidth);
            Assert.Equal("detail", reloaded.ActivePanelId);
            Assert.False(reloaded.IsPanelVisible("packet"));
            Assert.True(reloaded.IsPanelVisible("detail"));
            Assert.True(reloaded.IsGroupCollapsed(WorkspacePanelGroup.Service));
            Assert.Empty(log.Entries);

            // 坏文件：回退默认、原文件备份为 .bad、记 WKS-2001 Warn
            File.WriteAllText(path, "{ not-json");
            var fallback = new WorkspaceLayoutService(new JsonWorkspacePanelStateStore(path, log, debounce: TimeSpan.Zero));
            Assert.Equal(WorkspaceLayoutState.Default, fallback.State);
            Assert.True(File.Exists(path + ".bad"));
            Assert.Contains(log.Entries, entry => entry.EventId == "WKS-2001" && entry.Level == NetLens.Kernel.Errors.LogLevel.Warn);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DetailDock_WindowStartFor_AlignsNoteJumpToPageBounds()
    {
        // 跨窗备注跳转：窗口按 4096 字节对齐，边界值必须落在所属的那一窗。
        Assert.Equal(0, DetailDock.WindowStartFor(0));
        Assert.Equal(0, DetailDock.WindowStartFor(4095));
        Assert.Equal(4096, DetailDock.WindowStartFor(4096));
        Assert.Equal(4096, DetailDock.WindowStartFor(5000));
        Assert.Equal(8192, DetailDock.WindowStartFor(8192));
    }

    /// <summary>记录日志的假接收器（断言 WKS-2001 等事件码）。</summary>
    private sealed class RecordingLogSink : NetLens.Kernel.Contracts.ILogSink
    {
        public List<LogEntry> Entries { get; } = [];

        public LogLevel MinLevel => LogLevel.Debug;

        public void Write(in LogEntry entry) => Entries.Add(entry);

        public void Flush()
        {
        }
    }

    /// <summary>同步执行的调度器假实现（测试不需要真实 Avalonia 消息循环）。</summary>
    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;

        public void Post(Action action) => action();

        public Task InvokeAsync(Func<Task> action) => action();
    }
}
