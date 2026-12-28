namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 主窗口（原型桌面外壳 §26.2 / §29.10）：左侧导航（抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信与小程序 +
/// 会话管理 / 协议工具箱 / 配置中心）+ 抓包通道页的会话条 / 目标条 / 工具栏 / 菜单栏 / 筛选栏 + 工作台 + 状态栏。
/// 视图零业务逻辑（ADR-0001/ADR-0002）：只做绑定命令、把选择事件转发给视图模型、用 500ms 定时器驱动增量拉取。
/// </summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly UiServices _ui;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dictionary<ShellPage, Control> _pageRoots = [];
    private readonly Dictionary<ShellPage, NavEntry> _nav = [];
    private readonly CapturePage _nicPage;
    private readonly TxnWorkbenchPage _appPage;
    private readonly TxnWorkbenchPage _webPage;
    private readonly LibraryPage _libraryPage;
    private readonly PanelWorkbenchPage _panelsPage;
    private readonly WeChatPage _weChatPage;
    private readonly PluginCenterPage? _pluginCenterPage;
    private readonly Border _sessBar;
    private readonly Grid _targetHost;
    private readonly Border _nicBar;
    private readonly Border _appBar;
    private readonly Border _webBar;
    private readonly Border _pickerHost;
    private StackPanel? _appPickerList;
    private const double PickerWidth = 264;
    private bool _pickerCollapsed;
    private string _appFilter = string.Empty;
    private readonly Grid _toolHost;
    private readonly Border _captureToolbar;
    private readonly Border _webToolbar;
    private readonly Border _menuBar;
    private readonly ContentControl _filterHost;
    private readonly Border _startBtn;
    private readonly Border _stopBtn;
    private readonly Border _restartBtn;
    private readonly Border _clearBtn;
    private readonly TextBlock _captureCountText;
    private readonly TextBlock _webCountText;
    private readonly Border _sessDot;
    private readonly TextBlock _sessName;
    private readonly StackPanel _sessTags;
    private readonly TextBlock _sessInfo;
    private readonly Border _statusDot;
    private readonly TextBlock _statusCapture;
    private readonly TextBlock _statusCounts;
    private readonly TextBlock _statusBlocked;
    private readonly TextBlock _statusModified;
    private readonly Border _navFootDot;
    private readonly TextBlock _navFootText;
    private readonly TextBlock _statusRight;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly List<(Key Key, KeyModifiers Modifiers, Func<bool> Invoke)> _shortcuts = [];
    private string? _noticeText;
    private IBrush? _noticeBrush;
    private bool _updating;

    /// <summary>构造主窗口并绑定外壳视图模型。</summary>
    /// <param name="shell">外壳视图模型（组合根解析）。</param>
    /// <param name="ui">界面服务聚合（导航 / 剪贴板 / 调度等，§30.3）。</param>
    public MainWindow(ShellViewModel shell, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(ui);
        _shell = shell;
        _ui = ui;
        DataContext = shell;
        Title = ui.Localization["app.title"];
        Width = 1320;
        Height = 860;
        MinWidth = 1120;
        MinHeight = 680;
        Background = Ui.P.Bg;

        _nicPage = new CapturePage(shell.Capture, this, ui.Dispatcher, ui.Panels);
        _appPage = new TxnWorkbenchPage("app", shell.Capture, shell.Library, this, ui.Dispatcher, ui.Panels);
        _webPage = new TxnWorkbenchPage("web", shell.Capture, shell.Library, this, ui.Dispatcher, ui.Panels);
        // 清空 / 筛选 / 收到新包导致显示数量变化时刷新工具栏「已显示」：
        // 清空后 RefreshAll 经调度器异步执行，仅靠 UpdateChrome 的同步刷新会把旧计数留在工具栏。
        _nicPage.DisplayedCountChanged += OnDisplayedCountChanged;
        _appPage.DisplayedCountChanged += OnDisplayedCountChanged;
        _webPage.DisplayedCountChanged += OnDisplayedCountChanged;
        var diagPage = new DiagPage(shell.Capture, shell.Library, ui.Dispatcher, shell.AttributionDiagnostics);
        _weChatPage = new WeChatPage(shell.WeChat, this, ui);
        _libraryPage = new LibraryPage(shell.Library, this, ui);
        var toolboxPage = new ToolboxPage(shell, this);
        // 面板工作台先于配置中心构造：把工作区 20 面板登记进 ui.Panels，配置中心才能统一开关显隐
        _panelsPage = new PanelWorkbenchPage(shell, this, ui, shell.Panels);
        _pluginCenterPage = shell.PluginCenter is { } pluginCenter ? new PluginCenterPage(this, pluginCenter) : null;
        var configPage = new ConfigPage(shell.Capture, this, ui);

        _pageRoots[ShellPage.Nic] = _nicPage.Root;
        _pageRoots[ShellPage.App] = _appPage.Root;
        _pageRoots[ShellPage.Web] = _webPage.Root;
        _pageRoots[ShellPage.Diag] = diagPage.Root;
        _pageRoots[ShellPage.WeChat] = _weChatPage.Root;
        _pageRoots[ShellPage.Sessions] = _libraryPage.Root;
        _pageRoots[ShellPage.Toolbox] = toolboxPage.Root;
        _pageRoots[ShellPage.Config] = configPage.Root;
        _pageRoots[ShellPage.Panels] = _panelsPage.Root;
        _pageRoots[ShellPage.Plugins] = _pluginCenterPage?.Root ?? new Border
        {
            Child = Ui.Text("插件中心未接入：当前宿主没有 PluginCenterViewModel。", 12, Ui.P.Muted),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _sessBar = BuildSessBar(out _sessDot, out _sessName, out _sessTags, out _sessInfo);
        _targetHost = new Grid();
        _nicBar = BuildBarHost();
        _appBar = BuildBarHost();
        _webBar = BuildBarHost();
        _targetHost.Children.Add(_nicBar);
        _targetHost.Children.Add(_appBar);
        _targetHost.Children.Add(_webBar);

        // 网卡 / 应用页左侧选择列表（列表选择替代原先挤在目标条里的全部 chip）
        _pickerHost = new Border
        {
            Width = PickerWidth,
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Divider,
            BorderThickness = new Thickness(0, 0, 1, 0),
            IsVisible = false,
        };

        _toolHost = new Grid();
        _captureToolbar = BuildCaptureToolbar(out _startBtn, out _stopBtn, out _restartBtn, out _clearBtn, out _captureCountText);
        _webToolbar = BuildWebToolbar(out _webCountText);
        _toolHost.Children.Add(_captureToolbar);
        _toolHost.Children.Add(_webToolbar);
        _menuBar = new Border
        {
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 30,
        };
        _filterHost = new ContentControl();

        Content = BuildContent(out _statusDot, out _statusCapture, out _statusCounts, out _statusBlocked, out _statusModified, out _statusRight, out _navFootDot, out _navFootText);

        _shell.PropertyChanged += OnShellChanged;
        _shell.Capture.PropertyChanged += OnCaptureChanged;
        _shell.Library.PropertyChanged += OnLibraryChanged;
        _shell.Library.SessionItems.CollectionChanged += OnSessionsChanged;
        _shell.Capture.Interfaces.CollectionChanged += OnInterfacesChanged;
        _shell.Capture.RunningApps.CollectionChanged += OnAppsChanged;
        _shell.TargetsBar.PropertyChanged += OnTargetsBarChanged;
        // 目标条「选择应用…」/ PickAppsCommand：抓包中重新选择目标集合走应用选择器对话框（返回结果整体热更新）。
        _shell.TargetsBar.AttachPicker(PickAppsAsync);
        // 目标条「归属诊断」/ OpenAttributionDiagnosticsCommand：切到归属诊断页并刷新诊断。
        _shell.TargetsBar.AttachDiagnosticsOpener(OpenAttributionDiagnostics);
        if (_shell.AttributionDiagnostics is { } attributionDiagnostics)
        {
            attributionDiagnostics.AttachExportPathPicker(_ => PickDiagnosticsPathAsync());
            attributionDiagnostics.AttachComponentGuide(text => _ = _ui.Dialogs.AlertAsync("归属组件指南", text));
        }

        // 状态栏右侧一栏复用为「通知 / 忙碌」提示（§30.3 INotificationService / IShellBusyService）
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            _noticeText = null;
            UpdateStatusRight();
        };
        _ui.Notifications.Notified += OnNotified;
        _ui.Busy.Changed += OnBusyChanged;
        RegisterShortcuts();

        // 抓包进行中每 500ms 拉一次新包：抓包线程只计数，表格更新永远在 UI 线程
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await RunPollAsync();
        Loaded += async (_, _) =>
        {
            _pollTimer.Start();
            await RunSafeAsync(() => _shell.LoadAsync());
            ApplyPage();
        };
        Closed += (_, _) =>
        {
            _pollTimer.Stop();
            // 服务是单例：窗口重建（外观切换）后旧窗必须退订，否则事件会留住已关闭窗口。
            _ui.Notifications.Notified -= OnNotified;
            _ui.Busy.Changed -= OnBusyChanged;
            _shell.TargetsBar.PropertyChanged -= OnTargetsBarChanged;
            _shell.TargetsBar.AttachDiagnosticsOpener(null);
            if (_shell.AttributionDiagnostics is { } attributionDiagnostics)
            {
                attributionDiagnostics.AttachExportPathPicker(null);
                attributionDiagnostics.AttachComponentGuide(null);
            }
        };
    }

    /// <summary>外壳视图模型（供页面导航）。</summary>
    internal ShellViewModel Shell => _shell;

    private Grid BuildContent(
        out Border statusDot,
        out TextBlock statusCapture,
        out TextBlock statusCounts,
        out TextBlock statusBlocked,
        out TextBlock statusModified,
        out TextBlock statusRight,
        out Border navFootDot,
        out TextBlock navFootText)
    {
        var palette = Ui.P;
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Background = palette.Bg };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("172,*") };
        body.Children.Add(BuildSide(out navFootDot, out navFootText));

        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*") };
        main.Children.Add(_sessBar);
        Grid.SetRow(_targetHost, 1);
        main.Children.Add(_targetHost);
        Grid.SetRow(_toolHost, 2);
        main.Children.Add(_toolHost);
        Grid.SetRow(_menuBar, 3);
        main.Children.Add(_menuBar);
        Grid.SetRow(_filterHost, 4);
        main.Children.Add(_filterHost);

        var pageHost = new Grid();
        foreach (var page in _pageRoots.Values)
        {
            page.IsVisible = false;
            pageHost.Children.Add(page);
        }

        var pageArea = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(_pickerHost, 0);
        Grid.SetColumn(pageHost, 1);
        pageArea.Children.Add(_pickerHost);
        pageArea.Children.Add(pageHost);

        Grid.SetRow(pageArea, 5);
        main.Children.Add(pageArea);
        Grid.SetColumn(main, 1);
        body.Children.Add(main);
        root.Children.Add(body);

        var status = BuildStatusBar(out statusDot, out statusCapture, out statusCounts, out statusBlocked, out statusModified, out statusRight);
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        return root;
    }

    private Border BuildSide(out Border footDot, out TextBlock footText)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(2);
        stack.Margin = new Thickness(8, 10, 8, 8);

        var brand = Ui.HStack(8);
        brand.Margin = new Thickness(6, 2, 6, 10);
        brand.Children.Add(new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(6),
            Background = palette.Accent,
            Child = new TextBlock
            {
                Text = "N",
                FontSize = 11,
                FontWeight = FontWeight.ExtraBold,
                Foreground = palette.AccentFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        brand.Children.Add(Ui.Text("NetLens", 13, palette.Text, FontWeight.Bold));
        stack.Children.Add(brand);

        stack.Children.Add(Cap("抓包"));
        AddNav(stack, ShellPage.Nic, "抓包工作台", "pulse");
        AddNav(stack, ShellPage.App, "应用抓包", "apps");
        AddNav(stack, ShellPage.Web, "Web 抓包", "share");
        stack.Children.Add(SideSeparator());
        stack.Children.Add(Cap("诊断"));
        AddNav(stack, ShellPage.Diag, "归属诊断", "diag");
        stack.Children.Add(SideSeparator());
        stack.Children.Add(Cap("专项"));
        AddNav(stack, ShellPage.WeChat, "微信与小程序", "cube");
        AddNav(stack, ShellPage.Toolbox, "协议工具箱", "sliders");
        AddNav(stack, ShellPage.Panels, "面板工作台", "apps");

        var spacer = new Border { Height = 12 };
        stack.Children.Add(spacer);
        AddNav(stack, ShellPage.Sessions, "会话管理", "clock", "0");
        AddNav(stack, ShellPage.Config, "配置中心", "gear");
        AddNav(stack, ShellPage.Plugins, "插件中心", "cube");

        footDot = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            Background = palette.TagSlateFg,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
        };
        footText = new TextBlock
        {
            Text = "已停止",
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 15,
        };
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Margin = new Thickness(8, 8, 8, 2) };
        Grid.SetColumn(footDot, 0);
        Grid.SetColumn(footText, 1);
        foot.Children.Add(footDot);
        foot.Children.Add(footText);
        stack.Children.Add(foot);

        return new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };
    }

    private static TextBlock Cap(string text)
    {
        var block = Ui.Text(text, 10.5, Ui.P.Muted);
        block.Margin = new Thickness(8, 6, 8, 4);
        return block;
    }

    private static Border SideSeparator() => new()
    {
        Height = 1,
        Background = Ui.P.Divider,
        Margin = new Thickness(6, 8, 6, 8),
    };

    private void AddNav(StackPanel host, ShellPage page, string label, string icon, string? badge = null)
    {
        var palette = Ui.P;
        var indicator = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Background = palette.Accent,
            Margin = new Thickness(0, 7, 0, 7),
            IsVisible = false,
        };
        var iconControl = Ui.Icon(icon, 15, palette.Text);
        iconControl.Opacity = 0.82;
        iconControl.Margin = new Thickness(8, 0, 8, 0);
        var labelBlock = Ui.Text(label, 12.5, palette.Text, ellipsis: true);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,Auto,*,Auto") };
        Grid.SetColumn(indicator, 0);
        Grid.SetColumn(iconControl, 1);
        Grid.SetColumn(labelBlock, 2);
        grid.Children.Add(indicator);
        grid.Children.Add(iconControl);
        grid.Children.Add(labelBlock);
        TextBlock? badgeBlock = null;
        if (badge is not null)
        {
            badgeBlock = new TextBlock
            {
                Text = badge,
                FontSize = 9.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = palette.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 8, 0),
            };
            Grid.SetColumn(badgeBlock, 3);
            grid.Children.Add(badgeBlock);
        }

        var root = new Border
        {
            Height = 32,
            CornerRadius = new CornerRadius(4),
            Background = palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = grid,
        };
        root.PointerEntered += (_, _) =>
        {
            if (_shell.Page != page)
            {
                root.Background = palette.Hover;
            }
        };
        root.PointerExited += (_, _) =>
        {
            if (_shell.Page != page)
            {
                root.Background = palette.Transparent;
            }
        };
        root.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
            {
                _ui.Navigation.Navigate(page);
                e.Handled = true;
            }
        };
        host.Children.Add(root);
        _nav[page] = new NavEntry(root, indicator, labelBlock, badgeBlock);
    }

    private Border BuildSessBar(out Border dot, out TextBlock name, out StackPanel tags, out TextBlock info)
    {
        var palette = Ui.P;
        dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg };
        name = Ui.Text("未开始会话", 12, palette.Text, FontWeight.SemiBold, ellipsis: true);
        tags = Ui.HStack(6);
        info = Ui.Text(string.Empty, 11, palette.Muted, ellipsis: true);
        var actions = Ui.HStack(6);
        actions.Children.Add(SmallAction("切换", () => _ui.Navigation.Navigate(ShellPage.Sessions)));
        var export = SmallAction("导出", () => _ = RunSafeAsync(ExportCurrentAsync));
        ToolTip.SetTip(export, $"{GestureExport} 导出当前会话");
        actions.Children.Add(export);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"),
            ColumnSpacing = 7,
            Margin = new Thickness(12, 0, 12, 0),
        };
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(tags, 2);
        Grid.SetColumn(info, 3);
        Grid.SetColumn(actions, 4);
        grid.Children.Add(dot);
        grid.Children.Add(name);
        grid.Children.Add(tags);
        grid.Children.Add(info);
        grid.Children.Add(actions);
        return new Border
        {
            Height = 32,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    private static Border BuildBarHost() => new()
    {
        Height = 46,
        Background = Ui.P.Bg,
        BorderBrush = Ui.P.Divider,
        BorderThickness = new Thickness(0, 0, 0, 1),
    };

    private Border BuildCaptureToolbar(
        out Border start,
        out Border stop,
        out Border restart,
        out Border clear,
        out TextBlock countText)
    {
        var palette = Ui.P;
        var row = Ui.HStack(4);
        row.Margin = new Thickness(9, 0, 9, 0);
        start = ToolButton("启动", "play", () => _ = RunSafeAsync(() => _shell.Capture.StartAsync()), () => !_shell.Capture.IsCapturing, primary: true);
        stop = ToolButton("停止", "stop", () => _ = RunSafeAsync(() => _shell.Capture.StopAsync()), () => _shell.Capture.IsCapturing);
        restart = ToolButton("重新开始", "pulse", () => _ = RunSafeAsync(() => _shell.Capture.RestartAsync()), () => true);
        clear = ToolButton("清空", "x", () => _ = RunSafeAsync(ClearPacketsAsync), () => _shell.Capture.Packets.Count > 0);
        row.Children.Add(start);
        row.Children.Add(stop);
        row.Children.Add(restart);
        row.Children.Add(clear);
        row.Children.Add(ToolSeparator());
        row.Children.Add(ToolButton("配置", "gear", () => _ui.Navigation.Navigate(ShellPage.Config), () => true));
        row.Children.Add(ToolButton("断点", "sliders", () => _ui.Navigation.Navigate(ShellPage.Config), () => false));
        var follow = ToolButton("追踪流", "send", OpenFollowFromCurrent, () => FollowSessionId() is not null);
        ToolTip.SetTip(follow, $"{GestureFollow} 追踪流");
        row.Children.Add(follow);
        var modify = ToolButton("改包", "sliders", OpenModifyFromCurrent, () => CurrentSelectedPacket() is not null);
        ToolTip.SetTip(modify, "改包 / 封包 / 回抓验证（先选中一个包）");
        row.Children.Add(modify);

        countText = Ui.Text(string.Empty, 11, palette.Muted);
        countText.HorizontalAlignment = HorizontalAlignment.Right;
        countText.Margin = new Thickness(0, 0, 12, 0);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(row, 0);
        Grid.SetColumn(countText, 1);
        grid.Children.Add(row);
        grid.Children.Add(countText);
        return new Border
        {
            Height = 40,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    private Border BuildWebToolbar(out TextBlock countText)
    {
        var palette = Ui.P;
        var row = Ui.HStack(4);
        row.Margin = new Thickness(9, 0, 9, 0);
        row.Children.Add(ToolButton("会话管理", "clock", () => _ui.Navigation.Navigate(ShellPage.Sessions), () => true));
        row.Children.Add(ToolButton("刷新会话", "pulse", () => _ = RunSafeAsync(() => _shell.Library.RefreshAsync()), () => true));
        row.Children.Add(ToolButton("导出", "share", () => _ = RunSafeAsync(() => _shell.Library.ExportAsync()), () => _shell.Library.SelectedSession is not null));
        var webModify = ToolButton("改包", "sliders", OpenModifyFromCurrent, () => CurrentSelectedPacket() is not null);
        ToolTip.SetTip(webModify, "改包 / 封包 / 回抓验证（先选中一个包）");
        row.Children.Add(webModify);
        countText = Ui.Text(string.Empty, 11, palette.Muted);
        countText.HorizontalAlignment = HorizontalAlignment.Right;
        countText.Margin = new Thickness(0, 0, 12, 0);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(row, 0);
        Grid.SetColumn(countText, 1);
        grid.Children.Add(row);
        grid.Children.Add(countText);
        return new Border
        {
            Height = 40,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    private static Border BuildStatusBar(
        out Border dot,
        out TextBlock capture,
        out TextBlock counts,
        out TextBlock blocked,
        out TextBlock modified,
        out TextBlock right)
    {
        var palette = Ui.P;
        dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg };
        capture = Ui.Text("已停止", 11, palette.Muted);
        var statusText = Ui.Text(string.Empty, 11, palette.Muted, ellipsis: true);
        statusText.Bind(TextBlock.TextProperty, new Binding(nameof(ShellViewModel.StatusText)));
        counts = Ui.Text("0 已捕获", 11, palette.Muted);
        blocked = Ui.Text("拦截 0", 11, palette.Muted);
        modified = Ui.Text("修改 0", 11, palette.Muted);
        right = Ui.Text("NetLens 桌面 · 本地处理", 10.5, palette.Muted, ellipsis: true);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(10, 0, 10, 0),
        };
        var children = new Control[] { dot, capture, statusText, counts, blocked, modified, right };
        for (var i = 0; i < children.Length; i++)
        {
            Grid.SetColumn(children[i], i);
            grid.Children.Add(children[i]);
        }

        return new Border
        {
            Height = 28,
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid,
        };
    }

    private static Border ToolButton(string label, string icon, Action onClick, Func<bool> isEnabled, bool primary = false)
    {
        var palette = Ui.P;
        var content = Ui.HStack(5);
        content.Children.Add(Ui.Icon(icon, 12, primary ? palette.AccentFg : palette.Text));
        content.Children.Add(Ui.Text(label, 11.5, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : FontWeight.Normal));
        var button = new Border
        {
            Child = content,
            Background = primary ? palette.Accent : palette.Transparent,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 5, 9, 5),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.PointerEntered += (_, _) =>
        {
            if (isEnabled())
            {
                button.Background = primary ? palette.Accent : palette.Hover;
            }
        };
        button.PointerExited += (_, _) => button.Background = primary ? palette.Accent : palette.Transparent;
        button.PointerPressed += (_, e) =>
        {
            if (isEnabled() && e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            {
                onClick();
                e.Handled = true;
            }
        };
        return button;
    }

    private static Border ToolSeparator() => new()
    {
        Width = 1,
        Height = 16,
        Background = Ui.P.Divider,
        Margin = new Thickness(4, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border SmallAction(string label, Action onClick)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(label, 10.5, palette.Text),
            onClick,
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(7, 3, 7, 3));
    }

    private static Border MakeChip(Control content, bool selected, Action onClick, bool dashed = false)
    {
        var palette = Ui.P;
        var chip = new Border
        {
            Height = 26,
            Padding = new Thickness(9, 0, 9, 0),
            CornerRadius = new CornerRadius(999),
            Background = selected ? palette.AccentSoft : (dashed ? palette.Transparent : palette.Surface),
            BorderBrush = selected ? palette.Transparent : palette.Border,
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
        chip.PointerEntered += (_, _) =>
        {
            if (!selected)
            {
                chip.Background = palette.Hover;
            }
        };
        chip.PointerExited += (_, _) => chip.Background = selected ? palette.AccentSoft : (dashed ? palette.Transparent : palette.Surface);
        chip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
            {
                onClick();
                e.Handled = true;
            }
        };
        return chip;
    }

    private void ApplyPage()
    {
        var page = _shell.Page;
        if (!_shell.Capture.IsCapturing)
        {
            if (page == ShellPage.App)
            {
                _shell.Capture.SelectedMode = "应用";
            }
            else if (page == ShellPage.Nic)
            {
                _shell.Capture.SelectedMode = "网卡";
            }
        }

        foreach (var (key, control) in _pageRoots)
        {
            control.IsVisible = key == page;
        }

        var channel = _shell.IsChannelPage;
        _sessBar.IsVisible = channel;
        _targetHost.IsVisible = channel;
        _toolHost.IsVisible = channel;
        _menuBar.IsVisible = channel;
        _filterHost.IsVisible = channel;
        _pickerHost.IsVisible = channel && !_pickerCollapsed && page is (ShellPage.Nic or ShellPage.App);
        if (channel)
        {
            _filterHost.Content = page switch
            {
                ShellPage.Nic => _nicPage.FilterRoot,
                ShellPage.App => _appPage.FilterRoot,
                _ => _webPage.FilterRoot,
            };
            _captureToolbar.IsVisible = page is ShellPage.Nic or ShellPage.App;
            _webToolbar.IsVisible = page == ShellPage.Web;
            UpdateMenuBar();
            UpdateTargetBar();
            UpdateToolbar();
        }

        ApplyNav();
        UpdateChrome();
        UpdateStatusBar();
        if (page == ShellPage.Sessions)
        {
            // 进入会话管理即刷新会话列表：刚结束的网卡 / 应用 / 代理会话无需先点「刷新」才出现。
            _libraryPage.OnShown();
        }

        if (page == ShellPage.Panels)
        {
            _panelsPage.OnShown();
        }

        if (page == ShellPage.WeChat)
        {
            _ = RunSafeAsync(_weChatPage.ActivateAsync);
        }

        if (page == ShellPage.Plugins && _pluginCenterPage is { } pluginCenterPage)
        {
            _ = RunSafeAsync(pluginCenterPage.ActivateAsync);
        }

        if (page == ShellPage.Diag && _shell.AttributionDiagnostics is { } diagnostics)
        {
            _ = RunSafeAsync(() => diagnostics.RefreshAsync());
        }
    }

    private void ApplyNav()
    {
        var palette = Ui.P;
        foreach (var (page, entry) in _nav)
        {
            var on = page == _shell.Page;
            entry.Root.Background = on ? palette.Selected : palette.Transparent;
            entry.Label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            entry.Indicator.IsVisible = on;
        }
    }

    private void UpdateTargetBar(bool rebuildPicker = true)
    {
        var page = _shell.Page;
        _nicBar.IsVisible = page == ShellPage.Nic;
        _appBar.IsVisible = page == ShellPage.App;
        _webBar.IsVisible = page == ShellPage.Web;
        _pickerHost.IsVisible = !_pickerCollapsed && page is (ShellPage.Nic or ShellPage.App);
        switch (page)
        {
            case ShellPage.Nic:
                _nicBar.Child = BuildNicBar();
                if (rebuildPicker && !_pickerCollapsed)
                {
                    _pickerHost.Child = BuildNicPicker();
                }

                break;
            case ShellPage.App:
                _appBar.Child = BuildAppBar();
                if (rebuildPicker && !_pickerCollapsed)
                {
                    _pickerHost.Child = BuildAppPicker();
                }

                break;
            case ShellPage.Web:
                _webBar.Child = BuildWebBar();
                break;
            default:
                break;
        }
    }

    private void TogglePicker()
    {
        _pickerCollapsed = !_pickerCollapsed;
        UpdateTargetBar();
    }

    private Grid BuildNicBar()
    {
        var palette = Ui.P;
        var selected = _shell.Capture.SelectedInterfaces;
        var summaryText = selected.Count switch
        {
            0 => "未选网卡：在左侧列表点击选择",
            1 => selected[0].Addresses.Count == 0
                ? $"{selected[0].Name} · {selected[0].Id}"
                : $"{selected[0].Name} · {string.Join(" · ", selected[0].Addresses.Take(2))}",
            _ => $"已选 {selected.Count.ToString(CultureInfo.InvariantCulture)} 张：{string.Join(" + ", selected.Select(item => item.Name))}",
        };
        var summary = Ui.Text(summaryText, 11.5, selected.Count == 0 ? palette.Muted : palette.Text, selected.Count == 0 ? FontWeight.Normal : FontWeight.SemiBold, ellipsis: true);
        var bpf = Ui.Input(text: _shell.Capture.BpfFilter, watermark: "BPF 过滤（如 tcp port 80）", mono: true, height: 24);
        bpf.Width = 180;
        bpf.Bind(TextBox.TextProperty, new Binding(nameof(CaptureViewModel.BpfFilter)) { Source = _shell.Capture, Mode = BindingMode.TwoWay });
        var proxyPort = Ui.Input(text: _shell.Capture.ProxyPortText, watermark: "代理端口", mono: true, height: 24);
        proxyPort.Width = 66;
        proxyPort.Bind(TextBox.TextProperty, new Binding(nameof(CaptureViewModel.ProxyPortText)) { Source = _shell.Capture, Mode = BindingMode.TwoWay });
        var driverOk = !_shell.Capture.DriverText.StartsWith("抓包驱动不可用", StringComparison.Ordinal);
        var driverTag = Ui.Tag(driverOk ? "驱动可用" : "驱动不可用", driverOk ? palette.OkBg : palette.BadBg, driverOk ? palette.OkFg : palette.BadFg, 9.5, 17, 3);

        var right = Ui.HStack(6);
        right.Children.Add(ListToggleChip());
        right.Children.Add(proxyPort);
        right.Children.Add(bpf);
        right.Children.Add(driverTag);

        var label = Ui.Text("网卡", 11.5, palette.Muted);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(12, 0, 12, 0),
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(summary, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(label);
        grid.Children.Add(summary);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>网卡选择列表（左栏）：多选，抓包中点击热增删采集源（至少保留一张）。</summary>
    private Border BuildNicPicker()
    {
        var palette = Ui.P;
        var capture = _shell.Capture;
        var capturing = capture.IsCapturing && !capture.IsAppMode;
        var header = PickerHeader("网卡列表", $"{capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture)} 张", () => _ = RunSafeAsync(() => capture.RefreshInterfacesAsync()));
        var hint = Ui.Text(
            capturing ? "抓包中：点击切换采集网卡（热增删，至少保留 1 张）" : "点击选择 / 取消；可多选，多张网卡按多源归并采集",
            10.5,
            palette.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.LineHeight = 15;

        // 已选网卡置顶（主选在前），未选按系统顺序跟随，避免已选项被长列表埋没。
        var ordered = new List<NetworkInterfaceDto>(capture.Interfaces.Count);
        foreach (var picked in capture.SelectedInterfaces)
        {
            var match = capture.Interfaces.FirstOrDefault(item => string.Equals(item.Id, picked.Id, StringComparison.Ordinal));
            if (match is not null)
            {
                ordered.Add(match);
            }
        }

        foreach (var iface in capture.Interfaces)
        {
            if (!ordered.Any(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal)))
            {
                ordered.Add(iface);
            }
        }

        var list = new StackPanel { Spacing = 2 };
        foreach (var iface in ordered)
        {
            var on = capture.SelectedInterfaces.Any(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal));
            var captured = iface;
            var nameRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 5 };
            var statusIcon = Ui.Icon(iface.IsUp ? "pulse" : "stop", 11, iface.IsUp ? palette.OkFg : palette.Muted);
            statusIcon.VerticalAlignment = VerticalAlignment.Center;
            var nameText = Ui.Text(iface.Name, 11.5, on ? palette.AccentText : palette.Text, on ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true);
            Grid.SetColumn(statusIcon, 0);
            Grid.SetColumn(nameText, 1);
            nameRow.Children.Add(statusIcon);
            nameRow.Children.Add(nameText);

            var subText = iface.Addresses.Count > 0
                ? string.Join(" · ", iface.Addresses.Take(2))
                : iface.Description is { Length: > 0 } description && !string.Equals(description, iface.Name, StringComparison.Ordinal)
                    ? description
                    : "无地址";

            var body = Ui.VStack(1);
            body.Children.Add(nameRow);
            body.Children.Add(Ui.Text(subText, 10, palette.Muted, ellipsis: true));

            Control? trailing = null;
            if (iface.IsPrimary)
            {
                trailing = Ui.Tag("主选", palette.AccentSoft, palette.AccentText, 9, 16, 3);
            }
            else if (!iface.IsUp)
            {
                trailing = Ui.Tag("离线", palette.TagSlateBg, palette.TagSlateFg, 9, 16, 3);
            }

            var row = PickerRow(on, () => _ = RunSafeAsync(() => capture.ToggleInterfaceDuringCaptureAsync(captured)), body, trailing);
            ToolTip.SetTip(row, iface.Description is { Length: > 0 } tipDescription && !string.Equals(tipDescription, iface.Name, StringComparison.Ordinal) ? $"{iface.Name} · {tipDescription}" : iface.Name);
            list.Children.Add(row);
        }

        if (capture.Interfaces.Count == 0)
        {
            list.Children.Add(PickerEmpty("未发现可抓包接口（需要 Npcap + 管理员权限）"));
        }

        return PickerLayout(header, hint, list);
    }

    private Grid BuildAppBar()
    {
        var palette = Ui.P;
        var bar = _shell.TargetsBar;
        var capture = _shell.Capture;
        var right = Ui.HStack(6);
        string line1;
        string line2;
        var line1Muted = false;
        var line2Bad = false;

        if (bar.IsActive)
        {
            var targets = bar.Chips.Count == 0
                ? "等待首个目标…"
                : $"目标 {bar.Chips.Count.ToString(CultureInfo.InvariantCulture)} 个：{string.Join("、", bar.Chips.Take(4).Select(chip => chip.InstanceCount > 1 ? $"{chip.Name} ×{chip.InstanceCount.ToString(CultureInfo.InvariantCulture)}" : chip.Name))}{(bar.Chips.Count > 4 ? " 等" : string.Empty)}";
            line1 = $"抓包中 · {targets}";
            line2Bad = bar.StatusText.StartsWith("失败：", StringComparison.Ordinal);
            var summary = line2Bad
                ? bar.StatusText
                : bar.IsUpdating ? "目标更新中…" : bar.AttributionSummaryText;
            line2 = bar.Warning is { Length: > 0 } warning ? $"{summary} · 警告：{warning}" : summary;

            right.Children.Add(ListToggleChip());
            right.Children.Add(MakeChip(ChipLabel("选择应用…", palette.AccentText), selected: false, () => _ = RunSafeAsync(() => bar.PickAppsAsync())));

            var childrenOn = bar.IncludeChildren;
            right.Children.Add(MakeChip(ChipLabel($"含子进程：{(childrenOn ? "开" : "关")}", childrenOn ? palette.AccentText : palette.Muted), childrenOn, () => _ = RunSafeAsync(() => bar.ToggleChildrenAsync())));

            // 独立「含未来实例」开关：关闭固定为当前运行实例，开启还原为应用身份（会话中热更新）。
            var futureOn = bar.IncludeFutureInstances;
            right.Children.Add(MakeChip(ChipLabel(bar.FutureInstancesToggleText, futureOn ? palette.AccentText : palette.Muted), futureOn, () => _ = RunSafeAsync(() => bar.ToggleFutureInstancesAsync())));

            right.Children.Add(DiagnosticsChip(bar));
        }
        else
        {
            // 未抓包：左侧列表单选运行中应用，或「选择应用…」打开多选选择器（多目标 / 排除项 / 含子进程）。
            var selected = capture.SelectedApp;
            line1Muted = !capture.HasAppSelection && selected is null;
            line1 = capture.HasAppSelection
                ? capture.AppSelectionText
                : selected is null
                    ? "未选择目标应用：在左侧列表点击应用，或「选择应用…」多选"
                    : $"已选 {selected.Name}（PID {selected.Pid.ToString(CultureInfo.InvariantCulture)}）";
            line2 = $"运行中应用 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个 · 归属 推断（按目标应用）";

            right.Children.Add(ListToggleChip());
            right.Children.Add(MakeChip(ChipLabel("选择应用…", palette.AccentText), selected: false, () => _ = RunSafeAsync(PickStartupAppsAsync)));
            right.Children.Add(DiagnosticsChip(bar));
        }

        var texts = Ui.VStack(1);
        texts.VerticalAlignment = VerticalAlignment.Center;
        texts.Children.Add(Ui.Text(line1, 11.5, line1Muted ? palette.Muted : palette.Text, line1Muted ? FontWeight.Normal : FontWeight.SemiBold, ellipsis: true));
        texts.Children.Add(Ui.Text(line2, 10.5, line2Bad ? palette.BadFg : palette.Muted, ellipsis: true));

        var label = Ui.Text("目标应用", 11.5, palette.Muted);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(12, 0, 12, 0),
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(label);
        grid.Children.Add(texts);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>应用选择列表（左栏）：未抓包时单选，抓包中点击勾选/取消目标（热更新）。</summary>
    private Grid BuildAppPicker()
    {
        var palette = Ui.P;
        var capture = _shell.Capture;
        var bar = _shell.TargetsBar;
        var header = PickerHeader("应用列表", $"运行中 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个", () => _ = RunSafeAsync(() => capture.RefreshAppsAsync()));

        var search = Ui.Input(text: _appFilter, watermark: "搜索应用名 / PID / 路径", height: 26);
        search.TextChanged += (_, _) =>
        {
            var text = search.Text ?? string.Empty;
            if (string.Equals(_appFilter, text, StringComparison.Ordinal))
            {
                return;
            }

            _appFilter = text;
            RefreshAppPickerList();
        };

        var hint = Ui.Text(
            bar.IsActive ? "抓包中：点击勾选 / 取消目标（热更新，不中断抓包）" : "点击选择一个应用；多目标 / 排除项 / 含子进程请点「选择应用…」",
            10.5,
            palette.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.LineHeight = 15;

        _appPickerList = new StackPanel { Spacing = 2 };
        var scroll = new ScrollViewer
        {
            Content = _appPickerList,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        RefreshAppPickerList();

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(10, 10, 10, 8),
        };
        Grid.SetRow(header, 0);
        Grid.SetRow(search, 1);
        Grid.SetRow(hint, 2);
        Grid.SetRow(scroll, 3);
        grid.Children.Add(header);
        grid.Children.Add(search);
        grid.Children.Add(hint);
        grid.Children.Add(scroll);
        return grid;
    }

    /// <summary>刷新应用列表内容（保留搜索框与焦点，仅重建行）。</summary>
    private void RefreshAppPickerList()
    {
        if (_appPickerList is null)
        {
            return;
        }

        var palette = Ui.P;
        var capture = _shell.Capture;
        var bar = _shell.TargetsBar;
        _appPickerList.Children.Clear();
        var filter = _appFilter.Trim();
        var apps = capture.RunningApps
            .Where(app => filter.Length == 0
                || app.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || app.Pid.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal)
                || (app.Path?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        if (apps.Count == 0)
        {
            _appPickerList.Children.Add(PickerEmpty(capture.RunningApps.Count == 0
                ? "未发现运行中应用（可点「刷新」）"
                : $"没有匹配「{filter}」的应用"));
            return;
        }

        // 已选目标置顶（未选按名称 / PID 原顺序跟随），避免已选项被 200+ 行埋没。
        var rows = apps
            .Select(app =>
            {
                AppChipVm? chip = null;
                if (bar.IsActive)
                {
                    chip = bar.Chips.FirstOrDefault(item => item.Pids.Contains(app.Pid)
                        || (!item.IsPinned && string.Equals(item.Name, app.Name, StringComparison.OrdinalIgnoreCase)));
                }

                var selected = bar.IsActive ? chip is not null : capture.SelectedApp?.Pid == app.Pid;
                return (App: app, Chip: chip, Selected: selected);
            })
            .OrderByDescending(item => item.Selected)
            .ToList();

        foreach (var entry in rows)
        {
            var app = entry.App;
            var selected = entry.Selected;
            var captured = app;
            Action onClick;
            if (bar.IsActive)
            {
                var appId = entry.Chip?.AppId;
                onClick = () => _ = RunSafeAsync(() => selected && appId is { Length: > 0 } id ? bar.RemoveAppAsync(id) : bar.AddAppAsync(captured.Pid));
            }
            else
            {
                onClick = () => capture.SelectedApp = selected ? null : captured;
            }

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            var nameText = Ui.Text(app.Name, 11.5, selected ? palette.AccentText : palette.Text, selected ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true);
            var pidText = Ui.Text($"PID {app.Pid.ToString(CultureInfo.InvariantCulture)}", 9.5, palette.Muted, mono: true);
            pidText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(nameText, 0);
            Grid.SetColumn(pidText, 1);
            top.Children.Add(nameText);
            top.Children.Add(pidText);

            var body = Ui.VStack(1);
            body.Children.Add(top);
            if (!string.IsNullOrWhiteSpace(app.Path))
            {
                body.Children.Add(Ui.Text(app.Path, 9.5, palette.Muted, ellipsis: true));
            }

            var row = PickerRow(selected, onClick, body);
            ToolTip.SetTip(row, app.Path is { Length: > 0 } path ? $"{app.Name} · {path}" : app.Name);
            _appPickerList.Children.Add(row);
        }
    }

    private static Grid PickerHeader(string title, string countText, Action onRefresh)
    {
        var palette = Ui.P;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6 };
        var titleText = Ui.Text(title, 12, palette.Text, FontWeight.SemiBold);
        var countTag = Ui.Tag(countText, palette.TagSlateBg, palette.TagSlateFg, 9.5, 17, 3);
        var refresh = SmallAction("刷新", onRefresh);
        Grid.SetColumn(titleText, 0);
        Grid.SetColumn(countTag, 1);
        Grid.SetColumn(refresh, 3);
        grid.Children.Add(titleText);
        grid.Children.Add(countTag);
        grid.Children.Add(refresh);
        return grid;
    }

    private static Border PickerLayout(Control header, Control hint, StackPanel list)
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(10, 10, 10, 8),
        };
        var scroll = new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(header, 0);
        Grid.SetRow(hint, 1);
        Grid.SetRow(scroll, 2);
        grid.Children.Add(header);
        grid.Children.Add(hint);
        grid.Children.Add(scroll);
        return new Border { Child = grid };
    }

    private static Border PickerRow(bool selected, Action onClick, Control body, Control? trailing = null)
    {
        var palette = Ui.P;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        var mark = Ui.Text(selected ? "☑" : "☐", 13, selected ? palette.AccentText : palette.Muted);
        mark.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(mark, 0);
        Grid.SetColumn(body, 1);
        grid.Children.Add(mark);
        grid.Children.Add(body);
        if (trailing is not null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(trailing, 2);
            grid.Children.Add(trailing);
        }

        return Ui.Clickable(
            grid,
            onClick,
            bg: selected ? palette.Selected : palette.Transparent,
            border: selected ? palette.Accent : null,
            radius: 6,
            padding: new Thickness(7, 5, 7, 5));
    }

    private static TextBlock PickerEmpty(string text)
    {
        var block = Ui.Text(text, 11, Ui.P.Muted);
        block.TextWrapping = TextWrapping.Wrap;
        block.LineHeight = 16;
        return block;
    }

    private static StackPanel ChipLabel(string text, IBrush fg)
    {
        var content = Ui.HStack(4);
        content.Children.Add(Ui.Text(text, 10.5, fg));
        return content;
    }

    private Border ListToggleChip()
    {
        var palette = Ui.P;
        var content = Ui.HStack(4);
        content.Children.Add(Ui.Icon("sliders", 11, palette.AccentText));
        content.Children.Add(Ui.Text(_pickerCollapsed ? "显示列表" : "隐藏列表", 10.5, palette.AccentText));
        return MakeChip(content, selected: false, TogglePicker);
    }

    /// <summary>启动前选择应用：确认后切到按应用模式并保存完整待启动范围，供「开始抓包」直接使用。</summary>
    private async Task PickStartupAppsAsync()
    {
        var selection = await PickAppsAsync(CancellationToken.None).ConfigureAwait(true);
        if (selection is null)
        {
            return;
        }

        // 应用选择器属「应用抓包」页：切页后 ApplyPage 会在未抓包时把模式设为「应用」，再保存待启动范围。
        _shell.Navigate(ShellPage.App);
        _shell.Capture.SelectedMode = "应用";
        _shell.Capture.ApplyAppSelection(selection);
    }

    /// <summary>打开应用选择器对话框（组合根单例视图模型；取消返回 <c>null</c>，确认返回生成的选择）。</summary>
    private async Task<AppCaptureSelection?> PickAppsAsync(CancellationToken ct)
    {
        if (_shell.Picker is not { } picker)
        {
            return null;
        }

        picker.Reset();
        var dialog = new AppPickerDialog(picker);
        return await dialog.ShowDialog<AppCaptureSelection?>(this).ConfigureAwait(true);
    }

    /// <summary>目标条上的「归属诊断」chip（走目标条命令，未注入打开委托时只写可读提示）。</summary>
    private static Border DiagnosticsChip(CaptureTargetsBarViewModel bar)
    {
        var palette = Ui.P;
        var content = Ui.HStack(4);
        content.Children.Add(Ui.Text("归属诊断", 10.5, palette.AccentText));
        return MakeChip(content, selected: false, bar.OpenAttributionDiagnostics);
    }

    /// <summary>打开归属诊断页（目标条「归属诊断」）：未在当前页时导航触发刷新；已在该页则直接刷新诊断。</summary>
    private void OpenAttributionDiagnostics()
    {
        if (_shell.Page == ShellPage.Diag)
        {
            if (_shell.AttributionDiagnostics is { } same)
            {
                _ = RunSafeAsync(() => same.RefreshAsync());
            }

            return;
        }

        _shell.Navigate(ShellPage.Diag);
    }

    /// <summary>选择归属诊断包导出路径（默认 JSON；取消返回 <c>null</c>）。</summary>
    private async Task<string?> PickDiagnosticsPathAsync()
    {
        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions("导出诊断包（.json）", ["*.json"])).ConfigureAwait(true);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private Grid BuildWebBar()
    {
        var palette = Ui.P;
        var chips = Ui.HStack(6);
        foreach (var session in _shell.Library.SessionItems)
        {
            var on = _shell.Library.SelectedSession?.Id == session.Id;
            var content = Ui.HStack(5);
            content.Children.Add(Ui.Text($"#{session.Id.ToString(CultureInfo.InvariantCulture)} {session.Name}", 11.5, on ? palette.AccentText : palette.Text, on ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true));
            var captured = session;
            chips.Children.Add(MakeChip(content, on, () => _ = RunSafeAsync(() => _shell.Library.OpenSessionAsync(captured.Id))));
        }

        if (_shell.Library.SessionItems.Count == 0)
        {
            chips.Children.Add(Ui.Text("还没有会话：请到「会话管理」导入抓包文件", 11, palette.Muted));
        }

        var right = Ui.HStack(8);
        right.Children.Add(Ui.Text($"会话 {_shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture)} 个", 11, palette.Muted));
        return BuildTargetRow("数据源", chips, right);
    }

    private static Grid BuildTargetRow(string labelText, StackPanel chips, StackPanel right)
    {
        var label = Ui.Text(labelText, 11.5, Ui.P.Muted);
        var chipScroll = new ScrollViewer
        {
            Content = chips,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(12, 0, 12, 0),
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(chipScroll, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(label);
        grid.Children.Add(chipScroll);
        grid.Children.Add(right);
        return grid;
    }

    private void UpdateMenuBar()
    {
        var palette = Ui.P;
        var page = _shell.Page;
        var caption = page switch
        {
            ShellPage.Nic => "网卡工具 · 参考 Wireshark / easytshark",
            ShellPage.App => "应用工具 · 参考 FatbeansCreater",
            _ => "Web 工具 · 参考 Reqable + Fatbeans",
        };
        var left = Ui.HStack(4);
        left.Children.Add(Ui.Text(caption, 10, palette.Muted));
        left.Children.Add(ToolSeparator());
        left.Children.Add(MenuLink("会话管理", () => _ui.Navigation.Navigate(ShellPage.Sessions)));
        left.Children.Add(MenuLink("协议工具箱", () => _ui.Navigation.Navigate(ShellPage.Toolbox)));
        left.Children.Add(MenuLink("配置中心", () => _ui.Navigation.Navigate(ShellPage.Config)));
        left.Children.Add(MenuLink("追踪流", OpenFollowFromCurrent));

        var right = Ui.HStack(4);
        if (page is ShellPage.Nic or ShellPage.App)
        {
            var proxyOn = _shell.Capture.ProxyEnabled;
            right.Children.Add(MenuChip(proxyOn ? "代理：开" : "代理：关", proxyOn, () =>
            {
                _shell.Capture.ProxyEnabled = !proxyOn;
                UpdateMenuBar();
            }));
            if (proxyOn)
            {
                var systemOn = _shell.Capture.SystemProxyEnabled;
                right.Children.Add(MenuChip(systemOn ? "系统代理：开" : "系统代理：关", systemOn, () =>
                {
                    _shell.Capture.SystemProxyEnabled = !systemOn;
                    UpdateMenuBar();
                }));
            }

            right.Children.Add(MenuLink("安装根证书", () => _ = RunSafeAsync(() => _shell.Capture.InstallCertificateAsync())));
            right.Children.Add(Ui.Text("捕获数量：", 10.5, palette.Muted));
            foreach (var option in new[] { ("不限", string.Empty), ("500", "500"), ("1000", "1000"), ("10000", "10000") })
            {
                var on = string.Equals(_shell.Capture.MaxPacketsText, option.Item2, StringComparison.Ordinal);
                var label = Ui.Text(option.Item1, 10.5, on ? palette.AccentText : palette.Muted, on ? FontWeight.SemiBold : FontWeight.Normal);
                right.Children.Add(Ui.Clickable(
                    label,
                    () =>
                    {
                        _shell.Capture.MaxPacketsText = option.Item2;
                        UpdateMenuBar();
                    },
                    bg: on ? palette.AccentSoft : palette.Transparent,
                    radius: 999,
                    padding: new Thickness(7, 2, 7, 2)));
            }
        }
        else
        {
            right.Children.Add(Ui.Text("Web 事务来自导入会话（pcap / pcapng / har）", 10.5, palette.Muted));
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(9, 0, 9, 0),
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        _menuBar.Child = grid;
    }

    private static Border MenuLink(string text, Action onClick)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(text, 10.5, palette.Text),
            onClick,
            radius: 4,
            padding: new Thickness(7, 3, 7, 3));
    }

    private static Border MenuChip(string text, bool on, Action onClick)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(text, 10.5, on ? palette.AccentText : palette.Muted, on ? FontWeight.SemiBold : FontWeight.Normal),
            onClick,
            bg: on ? palette.AccentSoft : palette.Transparent,
            radius: 999,
            padding: new Thickness(7, 2, 7, 2));
    }

    /// <summary>通道页筛选结果数量变化：刷新工具栏「已捕获 / 已显示」（仅在通道页生效，其余页面无该计数条）。</summary>
    private void OnDisplayedCountChanged()
    {
        if (_shell.IsChannelPage)
        {
            UpdateToolbar();
        }
    }

    private void UpdateToolbar()
    {
        var capturing = _shell.Capture.IsCapturing;
        SetEnabled(_startBtn, !capturing);
        SetEnabled(_stopBtn, capturing);
        SetEnabled(_restartBtn, true);
        SetEnabled(_clearBtn, _shell.Capture.Packets.Count > 0);
        var page = _shell.Page;
        var total = page == ShellPage.Web ? _shell.Library.PacketRows.Count : _shell.Capture.Packets.Count;
        var displayed = page switch
        {
            ShellPage.Nic => _nicPage.DisplayedCount,
            ShellPage.App => _appPage.DisplayedCount,
            _ => _webPage.DisplayedCount,
        };
        _captureCountText.Text = $"已捕获 {total.ToString(CultureInfo.InvariantCulture)} · 已显示 {displayed.ToString(CultureInfo.InvariantCulture)}";
        _webCountText.Text = $"已捕获 {total.ToString(CultureInfo.InvariantCulture)} · 已显示 {displayed.ToString(CultureInfo.InvariantCulture)}";
    }

    private static void SetEnabled(Border button, bool enabled)
    {
        button.Opacity = enabled ? 1 : 0.45;
        button.Cursor = enabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
    }

    private void UpdateChrome()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            var palette = Ui.P;
            var page = _shell.Page;
            var capturing = _shell.Capture.IsCapturing;
            // 非通道页（会话管理 / 配置 / 诊断等）沿用最近一次抓包的通道，而不是一律落到「网卡通道」：
            // 刚结束应用通道会话再进会话管理，页脚应显示「已停止 · 应用通道 · 会话 #7」。
            var channel = page switch
            {
                ShellPage.App => "应用通道",
                ShellPage.Web => "Web 通道",
                ShellPage.Nic => "网卡通道",
                _ => _shell.Capture.LastCaptureChannel,
            };

            // 会话条
            _sessTags.Children.Clear();
            if (page == ShellPage.Web)
            {
                var session = _shell.Library.SelectedSession;
                _sessDot.Background = session is null ? palette.TagSlateFg : palette.OkFg;
                _sessName.Text = session?.Name ?? "未选择会话";
                _sessTags.Children.Add(Ui.Tag("Web 通道", palette.TagSlateBg, palette.TagSlateFg, 9.5, 18, 3));
                _sessTags.Children.Add(Ui.Tag(session is null ? "未选择" : "只读", session is null ? palette.UnkBg : palette.InfBg, session is null ? palette.UnkFg : palette.InfFg, 9.5, 18, 3));
                _sessInfo.Text = session is null
                    ? "在「会话管理」导入并选择会话后查看 Web 事务"
                    : $"开始 {session.StartedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)} · {session.PacketCount.ToString(CultureInfo.InvariantCulture)} 包 · {session.ByteCount.ToString(CultureInfo.InvariantCulture)} 字节";
            }
            else
            {
                _sessDot.Background = capturing ? palette.OkFg : palette.TagSlateFg;
                _sessName.Text = _shell.Capture.SessionId is { } id ? $"抓包会话 #{id.ToString(CultureInfo.InvariantCulture)}" : "未开始会话";
                _sessTags.Children.Add(Ui.Tag(channel, palette.TagSlateBg, palette.TagSlateFg, 9.5, 18, 3));
                _sessTags.Children.Add(Ui.Tag(capturing ? "抓包中" : "已停止", capturing ? palette.OkBg : palette.UnkBg, capturing ? palette.OkFg : palette.UnkFg, 9.5, 18, 3));
                _sessInfo.Text = $"已采集 {_shell.Capture.SeenCount.ToString(CultureInfo.InvariantCulture)} 包 · 表内 {_shell.Capture.Packets.Count.ToString(CultureInfo.InvariantCulture)} 行 · {(capturing ? "采集中" : "已停止")}";
            }

            // 侧栏页脚与徽标
            _navFootDot.Background = capturing ? palette.OkFg : palette.TagSlateFg;
            var sessionShort = page == ShellPage.Web
                ? (_shell.Library.SelectedSession?.Name ?? "未选择会话")
                : (_shell.Capture.SessionId is { } sid ? $"会话 #{sid.ToString(CultureInfo.InvariantCulture)}" : "未开始会话");
            _navFootText.Text = $"{(capturing ? "抓包中" : "已停止")} · {channel} · {sessionShort}";
            if (_nav.TryGetValue(ShellPage.Sessions, out var sessionsNav) && sessionsNav.Badge is not null)
            {
                sessionsNav.Badge.Text = _shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture);
            }

            // 状态栏
            _statusDot.Background = capturing ? palette.OkFg : palette.TagSlateFg;
            _statusCapture.Text = $"{(capturing ? "抓包中" : "已停止")} · {channel}";
            var packets = page == ShellPage.Web ? _shell.Library.PacketRows : _shell.Capture.Packets;
            var blocked = 0;
            var modified = 0;
            foreach (var packet in packets)
            {
                if (packet.Verdict == PacketVerdict.Blocked)
                {
                    blocked++;
                }
                else if (packet.Verdict == PacketVerdict.Modified)
                {
                    modified++;
                }
            }

            _statusCounts.Text = $"{packets.Count.ToString(CultureInfo.InvariantCulture)} 已捕获";
            _statusBlocked.Text = $"拦截 {blocked.ToString(CultureInfo.InvariantCulture)}";
            _statusModified.Text = $"修改 {modified.ToString(CultureInfo.InvariantCulture)}";

            if (_shell.IsChannelPage)
            {
                UpdateToolbar();
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateStatusBar() => UpdateChrome();

    private async Task ExportCurrentAsync()
    {
        if (_shell.Page is ShellPage.Nic or ShellPage.App && _shell.Capture.SessionId is { } id)
        {
            if (_shell.Library.CurrentSessionId != id)
            {
                await _shell.Library.RefreshAsync().ConfigureAwait(true);
                await _shell.Library.OpenSessionAsync(id).ConfigureAwait(true);
            }
        }

        if (_shell.Library.CurrentSessionId is null)
        {
            _ui.Navigation.Navigate(ShellPage.Sessions);
            return;
        }

        await _shell.Library.ExportAsync().ConfigureAwait(true);
    }

    /// <summary>当前通道可追踪的会话：实时/应用通道取抓包会话，Web 通道取库会话。</summary>
    private long? FollowSessionId() => _shell.Page switch
    {
        ShellPage.Nic or ShellPage.App => _shell.Capture.SessionId,
        ShellPage.Web => _shell.Library.CurrentSessionId,
        _ => null,
    };

    private void OpenFollowFromCurrent()
    {
        if (FollowSessionId() is { } sessionId)
        {
            OpenFollow(sessionId);
        }
    }

    /// <summary>按会话打开追踪流窗口（工具栏 / 右键菜单 / 快捷键共用）。</summary>
    internal void OpenFollow(long sessionId) =>
        new FollowStreamWindow(_shell.Follow, sessionId, _ui.Clipboard).Show();

    /// <summary>打开改包 / 封包 / 回抓验证对话框（F129：工具栏与包 / 请求行右键菜单共用）。</summary>
    /// <param name="packetId">源包 ID。</param>
    /// <param name="sequence">源包序号（标题展示）。</param>
    /// <param name="sessionId">源包所属会话 ID（可空）。</param>
    /// <param name="flow">五元组文本（预填目标主机端口；可空）。</param>
    internal void OpenModify(long packetId, long sequence, long? sessionId, string? flow)
    {
        if (_ui.Modify is not { } modify)
        {
            _ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "改包服务未接入");
            return;
        }

        new PacketModifyDialog(modify, packetId, sequence, sessionId, flow).Show(this);
    }

    /// <summary>当前选中包（抓包通道取实时选中包，Web 通道取 Web 工作台选中行，库页取会话管理页选中行）。</summary>
    private PacketRowDto? CurrentSelectedPacket()
    {
        if (_shell.Page is ShellPage.Nic or ShellPage.App)
        {
            return _shell.Capture.SelectedPacket;
        }

        return _shell.Page == ShellPage.Web ? _webPage.SelectedPacket ?? _libraryPage.SelectedRow : _libraryPage.SelectedRow;
    }

    /// <summary>当前通道的会话 ID（改包对话框登记回抓期望与回抓验证用）。</summary>
    private long? CurrentSelectedSessionId() => _shell.Page switch
    {
        ShellPage.Nic or ShellPage.App => _shell.Capture.SessionId,
        ShellPage.Web => _shell.Library.CurrentSessionId,
        _ => null,
    };

    private void OpenModifyFromCurrent()
    {
        if (CurrentSelectedPacket() is { } row)
        {
            OpenModify(row.Id, row.Sequence, CurrentSelectedSessionId() ?? _shell.Library.CurrentSessionId, row.Flow);
        }
    }

    /// <summary>窗口级异常兜底：写回当前页的状态文本并统一呈现（§30.3 IUiErrorPresenter），不弹未处理异常。</summary>
    internal async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            switch (_shell.Page)
            {
                case ShellPage.Nic or ShellPage.App or ShellPage.Config:
                    _shell.Capture.ReportUnexpected(ex);
                    break;
                case ShellPage.Toolbox:
                    _shell.Toolbox.ReportUnexpected(ex);
                    break;
                case ShellPage.Web or ShellPage.Diag or ShellPage.Sessions or ShellPage.Panels:
                    _shell.Library.ReportUnexpected(ex);
                    break;
                default:
                    break;
            }

            _ui.Errors.PresentFatal(ex);
        }
    }

    /// <summary>复制文本到剪贴板（工具箱与详情坞用；失败提示而不静默，UI 规范 §30.7）。</summary>
    internal async Task CopyAsync(string text)
    {
        if (!await _ui.Clipboard.SetTextAsync(text).ConfigureAwait(true))
        {
            _ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "复制失败：剪贴板不可用");
        }
    }

    /// <summary>把字节保存成 .bin（详情坞字节视图「导出 .bin」用）；取消返回 <c>null</c>。</summary>
    internal async Task<string?> SaveBytesAsync(byte[] bytes)
    {
        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions("导出字节（.bin）", ["*.bin"])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(true);
        return path;
    }

    /// <summary>把指定包载荷按格式导出为文本/原始字节文件（详情坞「导出包载荷」用）；取消或失败返回 <c>null</c>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="format">载荷导出格式。</param>
    internal async Task<string?> ExportPacketPayloadAsync(long packetId, PayloadExportFormat format)
    {
        var (extension, title) = format switch
        {
            PayloadExportFormat.Hex => (".hex", "导出载荷（Hex 文本）"),
            PayloadExportFormat.Base64 => (".b64", "导出载荷（Base64）"),
            PayloadExportFormat.Raw => (".bin", "导出载荷（原始字节）"),
            _ => (".txt", "导出载荷（文本）"),
        };
        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions(title, ["*" + extension])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return await _shell.Library.ExportPacketPayloadAsync(packetId, path, format).ConfigureAwait(true) ? path : null;
    }

    /// <summary>导出当前会话的手势（注册与提示共用同一常量，避免文案漂移）。</summary>
    private const string GestureExport = "Ctrl+E";

    /// <summary>追踪流手势。</summary>
    private const string GestureFollow = "Ctrl+Shift+F";

    /// <summary>注册快捷键（§30.3 IShortcutService）：注册表用于展示与冲突检查，行为由同一张表分发。</summary>
    private void RegisterShortcuts()
    {
        AddShortcut(Key.O, KeyModifiers.Control, "Ctrl+O", "会话管理·导入", () => _ui.Navigation.Navigate(ShellPage.Sessions));
        AddShortcut(Key.E, KeyModifiers.Control, GestureExport, "会话·导出", () => _ = RunSafeAsync(ExportCurrentAsync));
        AddShortcut(Key.F5, KeyModifiers.None, "F5", "当前页刷新", () => _ = RunSafeAsync(RefreshCurrentAsync));
        AddShortcut(Key.F, KeyModifiers.Control | KeyModifiers.Shift, GestureFollow, "追踪流", OpenFollowFromCurrent);

        // 冲突在启动时暴露，避免重复手势静默失效（§30.3 IShortcutService.Validate）。
        var conflicts = _ui.Shortcuts.Validate();
        if (conflicts.Count > 0)
        {
            _ui.Notifications.Show(
                UiNotificationLevel.Warning,
                LogEvents.UiInteractionDegraded,
                "快捷键冲突：" + string.Join("；", conflicts.Select(item => $"{item.Gesture} → {string.Join('/', item.Commands)}")));
        }
    }

    private void AddShortcut(Key key, KeyModifiers modifiers, string gesture, string command, Action invoke) =>
        AddShortcut(key, modifiers, gesture, command, () => { invoke(); return true; });

    /// <summary>
    /// 登记手势与行为；返回 <c>false</c> 表示该处理器当前不适用（如所在页未显示），由后续处理器接手。
    /// 页内组件（详情坞）用此重载登记局部手势，同一手势多页各登记一次不会报冲突。
    /// </summary>
    internal void AddShortcut(Key key, KeyModifiers modifiers, string gesture, string command, Func<bool> invoke)
    {
        _shortcuts.Add((key, modifiers, invoke));
        _ui.Shortcuts.Register(new UiShortcutBinding(gesture, command));
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        foreach (var (key, modifiers, invoke) in _shortcuts)
        {
            if (e.Key == key && e.KeyModifiers == modifiers && invoke())
            {
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private async Task RefreshCurrentAsync()
    {
        if (_shell.Page == ShellPage.Panels)
        {
            await _panelsPage.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (_shell.Page == ShellPage.WeChat)
        {
            await _shell.WeChat.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (_shell.Page == ShellPage.Diag)
        {
            if (_shell.AttributionDiagnostics is { } diagnostics)
            {
                await diagnostics.RefreshAsync().ConfigureAwait(true);
            }

            await _shell.Library.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (_shell.Page is ShellPage.Web or ShellPage.Sessions)
        {
            await _shell.Library.RefreshAsync().ConfigureAwait(true);
            return;
        }

        await _shell.Capture.LoadAsync().ConfigureAwait(true);
    }

    /// <summary>清空包表：抓包中清空会丢掉表格已采集的行（会话库不受影响），只在不可恢复时确认（§30.3 IDialogService）。</summary>
    private async Task ClearPacketsAsync()
    {
        if (_shell.Capture.IsCapturing
            && !await _ui.Dialogs.ConfirmAsync(
                "清空包表",
                "抓包进行中：表格里已采集的行清空后不会自动恢复（会话库中的包不受影响）。继续吗？",
                _ui.Localization["action.confirm"],
                _ui.Localization["action.cancel"]).ConfigureAwait(true))
        {
            return;
        }

        _shell.Capture.ClearPackets();
    }

    /// <summary>状态栏右侧：忙碌优先，其次最近通知（6 秒后回落到默认文案）。</summary>
    private void UpdateStatusRight()
    {
        var palette = Ui.P;
        if (_ui.Busy.IsBusy)
        {
            _statusRight.Text = $"{_ui.Busy.Title} · {_ui.Busy.Percent}%";
            _statusRight.Foreground = palette.AccentText;
        }
        else if (_noticeText is not null)
        {
            _statusRight.Text = _noticeText;
            _statusRight.Foreground = _noticeBrush ?? palette.Muted;
        }
        else
        {
            _statusRight.Text = "NetLens 桌面 · 本地处理";
            _statusRight.Foreground = palette.Muted;
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) => _ui.Dispatcher.Post(UpdateStatusRight);

    private void OnNotified(object? sender, UiNotification notification)
    {
        var palette = Ui.P;
        _noticeText = $"{LevelLabel(notification.Level)} · {notification.Code} · {notification.Message}";
        _noticeBrush = notification.Level switch
        {
            UiNotificationLevel.Error => palette.BadFg,
            UiNotificationLevel.Warning => palette.InfFg,
            UiNotificationLevel.Success => palette.OkFg,
            _ => palette.Muted,
        };
        _noticeTimer.Stop();
        _noticeTimer.Start();
        UpdateStatusRight();
    }

    private static string LevelLabel(UiNotificationLevel level) => level switch
    {
        UiNotificationLevel.Success => "成功",
        UiNotificationLevel.Warning => "警告",
        UiNotificationLevel.Error => "错误",
        _ => "信息",
    };

    /// <summary>
    /// 外观切换后重建控件树：颜色令牌在构建期取快照，只改 <see cref="Application.RequestedThemeVariant"/> 不会重绘手写控件。
    /// 先显示新窗再关旧窗，避免「最后窗口关闭」触发应用退出。
    /// </summary>
    internal void Recreate()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        var next = new MainWindow(_shell, _ui);
        desktop.MainWindow = next;
        next.Show();
        Close();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.Page))
        {
            ApplyPage();
        }
    }

    private void OnTargetsBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shell.Page != ShellPage.App)
        {
            return;
        }

        // 范围事件可能来自抓包线程、统计刷新来自 UI 轮询：统一投递到 UI 线程重建目标条。
        // 只有目标范围相关变化才重建左侧列表（统计 / 状态文本每 500ms 刷新，重建会打断搜索框输入）。
        var rebuildPicker = e.PropertyName is nameof(CaptureTargetsBarViewModel.Chips)
            or nameof(CaptureTargetsBarViewModel.IsActive)
            or nameof(CaptureTargetsBarViewModel.IncludeChildren)
            or nameof(CaptureTargetsBarViewModel.IncludeFutureInstances);
        _ui.Dispatcher.Post(() => UpdateTargetBar(rebuildPicker));
    }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.SessionId) or nameof(CaptureViewModel.StatisticsText))
        {
            // 抓包开始 / 结束会改变左侧列表的提示语义（可热增删 / 仅改选择）。
            if (e.PropertyName == nameof(CaptureViewModel.IsCapturing) && _shell.Page is (ShellPage.Nic or ShellPage.App))
            {
                UpdateTargetBar();
            }

            UpdateChrome();
            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.SelectedInterface) or nameof(CaptureViewModel.SelectedInterfaces) or nameof(CaptureViewModel.SelectedApp) or nameof(CaptureViewModel.SelectedMode) or nameof(CaptureViewModel.DriverText) or nameof(CaptureViewModel.HasAppSelection))
        {
            if (_shell.IsChannelPage)
            {
                UpdateTargetBar();
            }

            UpdateChrome();
        }
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SelectedSession) or nameof(MainViewModel.CurrentSessionId) or nameof(MainViewModel.StatusText))
        {
            if (_shell.IsChannelPage)
            {
                UpdateTargetBar();
            }

            UpdateChrome();
        }
    }

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.IsChannelPage)
        {
            UpdateTargetBar();
        }

        UpdateChrome();
    }

    private void OnInterfacesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.Nic)
        {
            UpdateTargetBar();
        }
    }

    private void OnAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.App)
        {
            UpdateTargetBar();
        }
    }

    private async Task RunPollAsync()
    {
        if (_shell.Capture.IsCapturing)
        {
            await RunSafeAsync(() => _shell.Capture.PollAsync());
            // 目标条归属统计随轮询刷新（未归属率过高时给出警告）；失败只写 Warning，不影响抓包。
            await RunSafeAsync(() => _shell.TargetsBar.RefreshStatsAsync());
        }
    }

    private sealed record NavEntry(Border Root, Border Indicator, TextBlock Label, TextBlock? Badge);
}
