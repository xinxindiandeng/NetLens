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
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Workspaces;
using NetLens.UI.Services;

/// <summary>
/// 主窗口（原型桌面外壳 §26.2 / §29.10，v3.13 布局）：
/// 64px 图标轨导航（抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信小程序 / 会话 / 配置）+
/// 42px 合并顶栏（会话按钮 + 目标摘要两行 + 通道入口 / 命令面板 / 列表显隐 / 配置 / 主题三态 / 强调色预设）+
/// 38px 单行工具栏（当前通道采集动作 + 右侧六分组面板二级菜单）+ 工作台（左侧选择列表卡片 + 页面 + 可收起右侧功能坞）+ 28px 状态栏（计数 + 服务开关）。
/// 视图零业务逻辑（ADR-0001/ADR-0002）：只做绑定命令、把选择事件转发给视图模型、用 500ms 定时器驱动增量拉取。
/// </summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly UiServices _ui;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dictionary<ShellPage, Control> _pageRoots = [];
    private readonly Dictionary<ShellPage, RailEntry> _nav = [];
    private readonly CapturePage _nicPage;
    private readonly TxnWorkbenchPage _appPage;
    private readonly TxnWorkbenchPage _webPage;
    private readonly LibraryPage _libraryPage;
    private readonly PanelWorkbenchPage _panelsPage;
    private readonly WeChatPage _weChatPage;
    private readonly PluginCenterPage? _pluginCenterPage;
    private readonly CommandPalette _palette;
    private readonly Border _rail;
    private readonly Border _topBar;
    private readonly Border _pickerHost;
    private readonly Border _dockHost;
    private readonly Grid _toolHost;
    private readonly Border _statusBar;
    private readonly Dictionary<string, Border> _toolbars = new(StringComparer.Ordinal);
    private readonly List<ToolEntry> _toolButtons = [];
    private readonly Dictionary<string, Border> _groupMenus = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> _svcButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _svcState = new(StringComparer.Ordinal) { ["api"] = false, ["webhook"] = false, ["mcp"] = false };
    // 顶栏会话按钮
    private readonly Border _sessButton;
    private readonly Border _sessDot;
    private readonly TextBlock _sessName;
    private readonly StackPanel _sessTags;
    // 顶栏目标摘要
    private readonly TextBlock _tbMain;
    private readonly TextBlock _tbSub;
    private readonly ContentControl _tbActionHost;
    private readonly Border _pickerToggleBtn;
    // 左侧选择列表
    private readonly TextBlock _pickerRailCount = Ui.Text("0", 10, Ui.P.Muted, mono: true);
    private StackPanel? _appPickerList;
    private bool _pickerCollapsed;
    private string _appFilter = string.Empty;
    // 右侧功能坞
    private string _dockPanelId = "detail";
    private bool _dockCollapsed = true;
    // 状态栏
    private readonly Border _statusDot;
    private readonly TextBlock _statusCapture;
    private readonly TextBlock _statusCounts;
    private readonly TextBlock _statusDisplay;
    private readonly TextBlock _statusBlocked;
    private readonly TextBlock _statusModified;
    private readonly TextBlock _statusSent;
    private readonly TextBlock _statusRight;
    // 分组菜单弹层
    private Popup? _openMenuPopup;
    private string? _openMenuGroup;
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
        Width = 1300;
        Height = 730;
        MinWidth = 1120;
        MinHeight = 640;
        Background = Ui.P.Bg;

        _nicPage = new CapturePage(shell.Capture, this, ui.Dispatcher, ui.Panels);
        _appPage = new TxnWorkbenchPage("app", shell.Capture, shell.Library, this, ui.Dispatcher, ui.Panels);
        _webPage = new TxnWorkbenchPage("web", shell.Capture, shell.Library, this, ui.Dispatcher, ui.Panels);
        // 清空 / 筛选 / 收到新包导致显示数量变化时刷新状态栏「显示」：
        // 清空后 RefreshAll 经调度器异步执行，仅靠 UpdateChrome 的同步刷新会把旧计数留在状态栏。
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

        _rail = BuildRail();
        _topBar = BuildTopBar(
            out _sessButton,
            out _sessDot,
            out _sessName,
            out _sessTags,
            out _tbMain,
            out _tbSub,
            out _tbActionHost,
            out _pickerToggleBtn);
        _toolHost = BuildToolbars();

        // 网卡 / 应用页左侧选择列表（卡片 228px；折叠后 34px 细轨可一键展开）
        _pickerHost = new Border
        {
            Width = ShellMetrics.PickerWidth,
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Divider,
            BorderThickness = new Thickness(0, 0, 1, 0),
            IsVisible = false,
        };

        // 右侧功能坞（256px 卡片，默认收起；工具栏分组菜单 / 查询行「工具」展开）
        _dockHost = new Border
        {
            Width = ShellMetrics.DockWidth,
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ShellMetrics.CardRadius),
            ClipToBounds = true,
            Margin = new Thickness(10, 8, 10, 8),
            IsVisible = false,
        };

        _statusBar = BuildStatusBar(out _statusDot, out _statusCapture, out _statusCounts, out _statusDisplay, out _statusBlocked, out _statusModified, out _statusSent, out _statusRight);

        _palette = new CommandPalette(BuildPaletteCommands(), OnPaletteRun);
        _palette.OpenChanged += OnPaletteOpenChanged;

        Content = BuildContent();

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
            CloseMenu();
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

    /// <summary>切换右侧功能坞显隐（工具栏「工具」/ 查询行「工具」/ 命令面板共用）。</summary>
    internal void ToggleDock() => SetDock(_dockCollapsed);

    /// <summary>设置右侧功能坞显隐。</summary>
    /// <param name="open">是否展开。</param>
    internal void SetDock(bool open)
    {
        _dockCollapsed = !open;
        _dockHost.IsVisible = _shell.IsChannelPage && open;
        if (open)
        {
            RebuildDock();
        }
    }

    private Grid BuildContent()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Background = Ui.P.Bg };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{ShellMetrics.RailWidth:0},*") };
        body.Children.Add(_rail);

        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        main.Children.Add(_topBar);
        Grid.SetRow(_toolHost, 1);
        main.Children.Add(_toolHost);

        var pageHost = new Grid();
        foreach (var page in _pageRoots.Values)
        {
            page.IsVisible = false;
            pageHost.Children.Add(page);
        }

        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(_pickerHost, 0);
        Grid.SetColumn(pageHost, 1);
        Grid.SetColumn(_dockHost, 2);
        content.Children.Add(_pickerHost);
        content.Children.Add(pageHost);
        content.Children.Add(_dockHost);
        Grid.SetRow(content, 2);
        main.Children.Add(content);

        Grid.SetColumn(main, 1);
        body.Children.Add(main);
        root.Children.Add(body);

        Grid.SetRow(_statusBar, 1);
        root.Children.Add(_statusBar);

        // 命令面板浮层覆盖整个窗口（含状态栏）
        Grid.SetRowSpan(_palette.Root, 2);
        root.Children.Add(_palette.Root);
        return root;
    }

    // ───────────────────────── 64px 图标轨 ─────────────────────────

    private Border BuildRail()
    {
        var palette = Ui.P;
        var top = new StackPanel { Spacing = 2 };
        top.Margin = new Thickness(0, 8, 0, 0);
        var brand = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(6),
            Background = palette.Accent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8),
            Child = new TextBlock
            {
                Text = "N",
                FontSize = 12,
                FontWeight = FontWeight.ExtraBold,
                Foreground = palette.AccentFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        ToolTip.SetTip(brand, "NetLens");
        top.Children.Add(brand);

        AddRailItem(top, ShellPage.Nic, "抓包工作台", "pulse", "nic");
        AddRailItem(top, ShellPage.App, "应用抓包", "apps", "app");
        AddRailItem(top, ShellPage.Web, "Web 抓包", "share", "web");
        top.Children.Add(new Border { Height = 1, Width = 32, Background = palette.Divider, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) });
        AddRailItem(top, ShellPage.Diag, "归属诊断", "diag");
        AddRailItem(top, ShellPage.WeChat, "微信小程序", "cube");

        var bottom = new StackPanel { Spacing = 2 };
        bottom.Margin = new Thickness(0, 0, 0, 6);
        AddRailItem(bottom, ShellPage.Sessions, "会话", "clock", badge: "0");
        AddRailItem(bottom, ShellPage.Config, "配置", "gear");

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        grid.Children.Add(top);
        Grid.SetRow(bottom, 2);
        grid.Children.Add(bottom);

        return new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = grid,
        };
    }

    private void AddRailItem(StackPanel host, ShellPage page, string label, string icon, string? channel = null, string? badge = null)
    {
        var palette = Ui.P;
        var iconHost = new Grid { Width = 26, Height = 20 };
        var iconControl = Ui.Icon(icon, 18, palette.Text);
        iconControl.HorizontalAlignment = HorizontalAlignment.Center;
        iconControl.VerticalAlignment = VerticalAlignment.Center;
        iconHost.Children.Add(iconControl);

        Border? live = null;
        if (channel is not null)
        {
            live = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = palette.TagSlateFg,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0),
            };
            iconHost.Children.Add(live);
        }

        TextBlock? badgeBlock = null;
        if (badge is not null)
        {
            badgeBlock = new TextBlock
            {
                Text = badge,
                FontSize = 9,
                FontWeight = FontWeight.SemiBold,
                Foreground = palette.AccentFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var badgeHost = new Border
            {
                MinWidth = 15,
                Height = 15,
                Padding = new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(8),
                Background = palette.Accent,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -2, -4, 0),
                Child = badgeBlock,
            };
            iconHost.Children.Add(badgeHost);
        }

        var labelBlock = Ui.Text(label, 10, palette.Muted, ellipsis: true);
        labelBlock.HorizontalAlignment = HorizontalAlignment.Center;
        labelBlock.TextAlignment = TextAlignment.Center;
        labelBlock.Margin = new Thickness(0, 3, 0, 0);
        labelBlock.MaxWidth = 56;

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(iconHost);
        stack.Children.Add(labelBlock);

        var indicator = new Border
        {
            Width = 3,
            Height = 22,
            CornerRadius = new CornerRadius(2),
            Background = palette.Accent,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        var grid = new Grid();
        grid.Children.Add(indicator);
        grid.Children.Add(stack);

        var root = new Border
        {
            Width = 54,
            Height = 50,
            CornerRadius = new CornerRadius(6),
            Background = palette.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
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
        ToolTip.SetTip(root, channel is null ? label : $"{label} · {(channel == "nic" ? "网卡" : channel == "app" ? "应用" : "Web")}通道");
        host.Children.Add(root);
        _nav[page] = new RailEntry(root, labelBlock, indicator, live, badgeBlock, channel);
    }

    // ───────────────────────── 42px 合并顶栏 ─────────────────────────

    private Border BuildTopBar(
        out Border sessButton,
        out Border sessDot,
        out TextBlock sessName,
        out StackPanel sessTags,
        out TextBlock mainText,
        out TextBlock subText,
        out ContentControl actionHost,
        out Border pickerToggle)
    {
        var palette = Ui.P;
        sessDot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg };
        sessName = Ui.Text("未开始会话", 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        sessName.MaxWidth = 170;
        sessTags = Ui.HStack(4);
        var sessContent = Ui.HStack(6);
        sessContent.VerticalAlignment = VerticalAlignment.Center;
        sessContent.Children.Add(sessDot);
        sessContent.Children.Add(sessName);
        sessContent.Children.Add(sessTags);
        var sessRoot = new Border
        {
            Height = 28,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            Background = palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = sessContent,
        };
        sessRoot.PointerEntered += (_, _) => sessRoot.Background = palette.Hover;
        sessRoot.PointerExited += (_, _) => sessRoot.Background = palette.Transparent;
        sessRoot.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(sessRoot).Properties.IsLeftButtonPressed)
            {
                _ui.Navigation.Navigate(ShellPage.Sessions);
                e.Handled = true;
            }
        };
        ToolTip.SetTip(sessRoot, "会话管理：切换 / 新建 / 保存 / 导出");
        sessButton = sessRoot;

        mainText = Ui.Text(string.Empty, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        subText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        var target = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        target.Children.Add(mainText);
        target.Children.Add(subText);

        actionHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };

        var search = ShellUi.IconButton("search", "命令面板 Ctrl+K", () => _palette.Open());
        pickerToggle = ShellUi.IconButton("panel", "隐藏左侧列表，让抓包区更宽", TogglePicker);
        var config = ShellUi.IconButton("gear", "配置中心 F4", () => _ui.Navigation.Navigate(ShellPage.Config));
        var themeBtn = BuildThemeButton();

        var accentRow = Ui.HStack(2);
        accentRow.VerticalAlignment = VerticalAlignment.Center;
        accentRow.Margin = new Thickness(4, 0, 0, 0);
        var dark = IsDarkTheme();
        foreach (var preset in UiTheme.AccentPresets)
        {
            var swatchHex = preset.Id.Length == 0
                ? (dark ? "#4CC2FF" : "#0067C0")
                : (dark ? preset.Dark![0] : preset.Light![0]);
            var selected = string.Equals(preset.Id, UiTheme.AccentId, StringComparison.Ordinal);
            var dot = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                BorderBrush = selected ? palette.Text : palette.Transparent,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(2),
                Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Color.Parse(swatchHex)),
                },
            };
            var capturedId = preset.Id;
            dot.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(dot).Properties.IsLeftButtonPressed || string.Equals(capturedId, UiTheme.AccentId, StringComparison.Ordinal))
                {
                    return;
                }

                UiTheme.SetAccent(capturedId);
                Recreate();
                e.Handled = true;
            };
            ToolTip.SetTip(dot, $"强调色：{preset.Name}");
            accentRow.Children.Add(dot);
        }

        var right = Ui.HStack(2);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(actionHost);
        right.Children.Add(search);
        right.Children.Add(pickerToggle);
        right.Children.Add(config);
        right.Children.Add(themeBtn);
        right.Children.Add(accentRow);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(10, 0, 10, 0),
        };
        Grid.SetColumn(sessRoot, 0);
        var sep = ShellUi.VSep(18, 0);
        Grid.SetColumn(sep, 1);
        Grid.SetColumn(target, 2);
        Grid.SetColumn(right, 3);
        grid.Children.Add(sessRoot);
        grid.Children.Add(sep);
        grid.Children.Add(target);
        grid.Children.Add(right);

        return new Border
        {
            Height = ShellMetrics.TopBarHeight,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    private Border BuildThemeButton()
    {
        var appearance = _ui.Theme.Appearance;
        var (icon, label) = appearance switch
        {
            UiAppearance.Light => ("sun", "亮色"),
            UiAppearance.Dark => ("moon", "暗色"),
            _ => ("monitor", "跟随系统"),
        };
        return ShellUi.IconButton(icon, $"主题：{label}（点击切换 跟随系统 / 亮色 / 暗色）", () => _ = RunSafeAsync(CycleThemeAsync));
    }

    private async Task CycleThemeAsync()
    {
        var next = _ui.Theme.Appearance switch
        {
            UiAppearance.System => UiAppearance.Light,
            UiAppearance.Light => UiAppearance.Dark,
            _ => UiAppearance.System,
        };
        await _ui.Theme.ApplyAsync(next, _ui.Theme.Motion).ConfigureAwait(true);
        Recreate();
    }

    private static bool IsDarkTheme()
    {
        try
        {
            return Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // ───────────────────────── 38px 单行工具栏 ─────────────────────────

    private Grid BuildToolbars()
    {
        var host = new Grid();
        _toolbars["nic"] = BuildToolbar("nic");
        _toolbars["app"] = BuildToolbar("app");
        _toolbars["web"] = BuildToolbar("web");
        foreach (var bar in _toolbars.Values)
        {
            bar.IsVisible = false;
            host.Children.Add(bar);
        }

        return host;
    }

    private Border BuildToolbar(string mode)
    {
        var palette = Ui.P;
        var left = Ui.HStack(4);
        left.Margin = new Thickness(8, 0, 8, 0);
        left.VerticalAlignment = VerticalAlignment.Center;

        void AddTool(string label, string icon, Action onClick, Func<bool> enabled, bool primary = false, Func<bool>? on = null)
        {
            var button = new ShellToolButton(label, icon, onClick, primary: primary, on: on?.Invoke() ?? false);
            button.Root.Margin = new Thickness(0);
            left.Children.Add(button.Root);
            _toolButtons.Add(new ToolEntry(mode, button, enabled, on));
        }

        void AddSep() => left.Children.Add(ShellUi.VSep(16, 4));

        var capture = _shell.Capture;
        if (mode == "nic")
        {
            AddTool("开始抓包", "play", () => _ = RunSafeAsync(() => capture.StartAsync()), () => !capture.IsCapturing, primary: true);
            AddTool("停止抓包", "stop", () => _ = RunSafeAsync(() => capture.StopAsync()), () => capture.IsCapturing);
            AddSep();
            AddTool("分析文件", "menu", () => _ui.Navigation.Navigate(ShellPage.Sessions), () => true);
            AddTool("保存", "check", () => _ = RunSafeAsync(ExportCurrentAsync), () => true);
            AddSep();
            AddTool("捕获过滤…", "sliders", () => _ui.Navigation.Navigate(ShellPage.Config), () => true);
            AddTool("断点", "sliders", () => _ui.Navigation.Navigate(ShellPage.Config), () => true);
        }
        else if (mode == "app")
        {
            AddTool("获取进程", "apps", () => _ = RunSafeAsync(PickStartupAppsAsync), () => true);
            AddSep();
            AddTool("启动", "play", () => _ = RunSafeAsync(() => capture.StartAsync()), () => !capture.IsCapturing, primary: true);
            AddTool("停止", "stop", () => _ = RunSafeAsync(() => capture.StopAsync()), () => capture.IsCapturing);
            AddTool("挂机", "pulse", () => _ = RunSafeAsync(() => capture.StopAsync()), () => capture.IsCapturing);
            AddTool("重开", "pulse", () => _ = RunSafeAsync(() => capture.RestartAsync()), () => true);
            AddTool("清空", "x", () => _ = RunSafeAsync(ClearPacketsAsync), () => capture.Packets.Count > 0);
            AddTool("断点", "sliders", () => _ui.Navigation.Navigate(ShellPage.Config), () => true);
        }
        else
        {
            AddTool($"代理 {capture.ProxyPortText}", "share", () => _ui.Navigation.Navigate(ShellPage.Config), () => true);
            AddSep();
            AddTool("启动", "play", () => _ = RunSafeAsync(() => capture.StartAsync()), () => !capture.IsCapturing, primary: true);
            AddTool("停止", "stop", () => _ = RunSafeAsync(() => capture.StopAsync()), () => capture.IsCapturing);
            AddTool("挂机", "pulse", () => _ = RunSafeAsync(() => capture.StopAsync()), () => capture.IsCapturing);
            AddTool("重开", "pulse", () => _ = RunSafeAsync(() => capture.RestartAsync()), () => true);
            AddTool("清空", "x", () => _ = RunSafeAsync(ClearPacketsAsync), () => capture.Packets.Count > 0);
            AddTool("断点", "sliders", () => _ui.Navigation.Navigate(ShellPage.Config), () => true);
        }

        var right = Ui.HStack(2);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(0, 0, 8, 0);
        foreach (var (group, label) in MenuGroups)
        {
            var items = WorkspacePanelCatalog.Descriptors.Where(panel => panel.Group == group).ToList();
            if (items.Count == 0)
            {
                continue;
            }

            var menuButton = new ShellToolButton(label, "chevron", () => ToggleGroupMenu(group), on: false);
            menuButton.Root.Padding = new Thickness(8, 0, 6, 0);
            ToolTip.SetTip(menuButton.Root, $"面板分组：{label}（点选面板在右侧功能坞展开）");
            right.Children.Add(menuButton.Root);
            _groupMenus[group.ToString()] = menuButton.Root;
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        return new Border
        {
            Height = ShellMetrics.ToolbarHeight,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }

    private static readonly (WorkspacePanelGroup Group, string Label)[] MenuGroups =
    [
        (WorkspacePanelGroup.Inspect, "检查"),
        (WorkspacePanelGroup.Analyze, "分析"),
        (WorkspacePanelGroup.Modify, "改写"),
        (WorkspacePanelGroup.Send, "发送"),
        (WorkspacePanelGroup.Service, "服务"),
        (WorkspacePanelGroup.Tool, "工具"),
        (WorkspacePanelGroup.System, "系统"),
    ];

    private void ToggleGroupMenu(WorkspacePanelGroup group)
    {
        var key = group.ToString();
        if (_openMenuGroup == key)
        {
            CloseMenu();
            return;
        }

        CloseMenu();
        if (!_groupMenus.TryGetValue(key, out var anchor))
        {
            return;
        }

        var palette = Ui.P;
        var items = WorkspacePanelCatalog.Descriptors.Where(panel => panel.Group == group).ToList();
        var stack = new StackPanel { Spacing = 1, Margin = new Thickness(4) };
        foreach (var panel in items)
        {
            var id = panel.Id;
            var row = Ui.HStack(8);
            row.Children.Add(Ui.Icon(string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey, 12, palette.Text));
            row.Children.Add(Ui.Text(panel.Title, 11.5, palette.Text, ellipsis: true));
            var item = Ui.Clickable(row, () => OpenDockPanel(id), radius: 4, padding: new Thickness(8, 6, 12, 6));
            if (string.Equals(id, _dockPanelId, StringComparison.Ordinal) && !_dockCollapsed)
            {
                item.Background = palette.AccentSoft;
            }

            stack.Children.Add(item);
        }

        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsLightDismissEnabled = true,
            Child = new Border
            {
                Margin = new Thickness(0, 2, 0, 0),
                Padding = new Thickness(2),
                Background = palette.Surface,
                BorderBrush = palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                MinWidth = 170,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, OffsetY = 6, Color = Color.FromArgb(0x30, 0, 0, 0) }),
                Child = stack,
            },
        };
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openMenuPopup, popup))
            {
                _openMenuPopup = null;
                _openMenuGroup = null;
                RefreshGroupMenuStates();
            }
        };
        _openMenuPopup = popup;
        _openMenuGroup = key;
        RefreshGroupMenuStates();
        popup.Open();
    }

    private void CloseMenu()
    {
        if (_openMenuPopup is { } popup)
        {
            _openMenuPopup = null;
            _openMenuGroup = null;
            popup.Close();
            RefreshGroupMenuStates();
        }
    }

    private void RefreshGroupMenuStates()
    {
        foreach (var (key, root) in _groupMenus)
        {
            var on = _openMenuGroup == key;
            var palette = Ui.P;
            root.Background = on ? palette.AccentSoft : palette.Transparent;
            root.BorderBrush = on ? palette.Accent : palette.Transparent;
        }
    }

    private void OpenDockPanel(string id)
    {
        _dockPanelId = id;
        CloseMenu();
        SetDock(true);
    }

    private void RebuildDock()
    {
        var palette = Ui.P;
        var panels = WorkspacePanelCatalog.Descriptors;
        var active = panels.FirstOrDefault(panel => string.Equals(panel.Id, _dockPanelId, StringComparison.Ordinal)) ?? panels[0];
        var channel = _shell.Page switch
        {
            ShellPage.Nic => "网卡",
            ShellPage.App => "应用",
            ShellPage.Web => "Web",
            _ => "网卡",
        };

        var tabs = Ui.HStack(2);
        tabs.Margin = new Thickness(4, 4, 4, 2);
        foreach (var panel in panels)
        {
            var id = panel.Id;
            var on = string.Equals(id, active.Id, StringComparison.Ordinal);
            var tab = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(4),
                Background = on ? palette.AccentSoft : palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = Ui.Icon(string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey, 13, on ? palette.AccentText : palette.Muted),
            };
            tab.PointerEntered += (_, _) =>
            {
                if (!on)
                {
                    tab.Background = palette.Hover;
                }
            };
            tab.PointerExited += (_, _) => tab.Background = on ? palette.AccentSoft : palette.Transparent;
            tab.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed)
                {
                    OpenDockPanel(id);
                    e.Handled = true;
                }
            };
            ToolTip.SetTip(tab, $"{panel.Title} · {WorkspacePanelCatalog.GroupLabel(panel.Group)}");
            tabs.Children.Add(tab);
        }

        var tabsScroll = new ScrollViewer
        {
            Content = tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        // 页签行窄时用滚轮横向滚动（原型 .dock-tabs 横向滑动）
        tabsScroll.PointerWheelChanged += (_, e) =>
        {
            var max = Math.Max(0, tabs.Bounds.Width - tabsScroll.Bounds.Width);
            var x = Math.Clamp(tabsScroll.Offset.X + (e.Delta.Y * 28), 0, max);
            tabsScroll.Offset = new Vector(x, 0);
            e.Handled = true;
        };

        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"),
            ColumnSpacing = 6,
            Margin = new Thickness(10, 4, 6, 8),
        };
        var headIcon = Ui.Icon(string.IsNullOrEmpty(active.IconKey) ? "cube" : active.IconKey, 13, palette.Text);
        var title = Ui.Text(active.Title, 12, palette.Text, FontWeight.SemiBold);
        var groupTag = ShellUi.Pill(WorkspacePanelCatalog.GroupLabel(active.Group));
        var close = ShellUi.IconButton("x", "收起功能坞", () => SetDock(false), size: 12);
        close.Width = 24;
        close.Height = 24;
        Grid.SetColumn(headIcon, 0);
        Grid.SetColumn(title, 1);
        Grid.SetColumn(groupTag, 2);
        Grid.SetColumn(close, 4);
        head.Children.Add(headIcon);
        head.Children.Add(title);
        head.Children.Add(groupTag);
        head.Children.Add(close);

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(12, 2, 12, 8) };
        body.Children.Add(new TextBlock
        {
            Text = DescribePanel(active),
            FontSize = 11,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
        });
        var info = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), RowSpacing = 5, ColumnSpacing = 8 };
        AddDockKv(info, 0, "分组", WorkspacePanelCatalog.GroupLabel(active.Group));
        AddDockKv(info, 1, "标识", active.Id);
        AddDockKv(info, 2, "模块", active.ModuleId ?? "内置");
        AddDockKv(info, 3, "能力", active.RequiredCapability ?? "无");
        body.Children.Add(info);
        body.Children.Add(Ui.Clickable(
            Ui.Text("在面板工作台中打开 →", 11, palette.AccentText, FontWeight.SemiBold),
            () => OpenPanelInWorkbench(active.Id),
            bg: palette.AccentSoft,
            radius: 4,
            padding: new Thickness(10, 6, 10, 6)));
        var bodyScroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var index = 1;
        for (var i = 0; i < panels.Count; i++)
        {
            if (string.Equals(panels[i].Id, active.Id, StringComparison.Ordinal))
            {
                index = i + 1;
                break;
            }
        }

        var foot = new Border
        {
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 5,
                Children =
                {
                    Ui.Icon("cube", 11, palette.Muted),
                    Ui.Text($"{index.ToString(CultureInfo.InvariantCulture)} / {panels.Count.ToString(CultureInfo.InvariantCulture)} · {channel}通道", 10, palette.Muted, ellipsis: true),
                    Ui.Text(_shell.Capture.IsCapturing ? "采集运行中" : "采集已停止", 10, palette.Muted),
                },
            },
        };
        Grid.SetColumn((Control)((Grid)foot.Child!).Children[1], 1);
        Grid.SetColumn((Control)((Grid)foot.Child!).Children[2], 2);

        _dockHost.Child = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { tabsScroll, head, bodyScroll, foot },
        };
        Grid.SetRow(head, 1);
        Grid.SetRow(bodyScroll, 2);
        Grid.SetRow(foot, 3);
    }

    private static void AddDockKv(Grid grid, int row, string key, string value)
    {
        var palette = Ui.P;
        var keyText = Ui.Text(key, 10.5, palette.Muted);
        var valueText = Ui.Text(value, 10.5, palette.Text, ellipsis: true);
        Grid.SetRow(keyText, row);
        Grid.SetRow(valueText, row);
        Grid.SetColumn(valueText, 1);
        grid.Children.Add(keyText);
        grid.Children.Add(valueText);
    }

    private static string DescribePanel(WorkspacePanelDescriptor panel) => panel.Group switch
    {
        WorkspacePanelGroup.Inspect => "检查类面板：查看选中包 / 请求的协议树、字节、备注与处理结论。",
        WorkspacePanelGroup.Modify => "改写类面板：拦截、修改、回复与重定向规则；命中后事务在改写队列中等待放行。",
        WorkspacePanelGroup.Send => "发送类面板：构造并发送自定义请求（HTTP / 原始报文）。",
        WorkspacePanelGroup.Analyze => "分析类面板：取值、流量统计、封包比对与 AI 辅助分析。",
        WorkspacePanelGroup.Tool => "工具类面板：解码器与协议工具箱。",
        WorkspacePanelGroup.Service => "服务类面板：日志、本地 API、WebHook 与转发器。",
        _ => "系统类面板：MCP、更新、AI 提供方与主页。",
    };

    private void OpenPanelInWorkbench(string id)
    {
        CloseMenu();
        _panelsPage.RequestOpen(id);
    }

    // ───────────────────────── 28px 状态栏 ─────────────────────────

    private Border BuildStatusBar(
        out Border dot,
        out TextBlock capture,
        out TextBlock counts,
        out TextBlock display,
        out TextBlock blocked,
        out TextBlock modified,
        out TextBlock sent,
        out TextBlock right)
    {
        var palette = Ui.P;
        dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg, VerticalAlignment = VerticalAlignment.Center };
        capture = Ui.Text("已停止", 10.5, palette.Muted);
        counts = Ui.Text("数据包总数：0 个", 10.5, palette.Muted);
        display = Ui.Text("显示 0", 10.5, palette.Muted);
        blocked = Ui.Text("已拦截 0", 10.5, palette.Muted);
        modified = Ui.Text("已修改 0", 10.5, palette.Muted);
        sent = Ui.Text("已发送 0", 10.5, palette.Muted);
        right = Ui.Text("NetLens 桌面 · 本地处理", 10, palette.Muted, ellipsis: true);
        right.MaxWidth = 260;

        var left = Ui.HStack(12);
        left.VerticalAlignment = VerticalAlignment.Center;
        left.Margin = new Thickness(10, 0, 0, 0);
        left.Children.Add(dot);
        left.Children.Add(capture);
        left.Children.Add(counts);
        left.Children.Add(display);
        left.Children.Add(blocked);
        left.Children.Add(modified);
        left.Children.Add(sent);
        left.Children.Add(right);

        var services = Ui.HStack(4);
        services.VerticalAlignment = VerticalAlignment.Center;
        services.Margin = new Thickness(0, 0, 10, 0);
        foreach (var (key, label) in new[] { ("proxy", "代理"), ("api", "API"), ("webhook", "WebHook"), ("mcp", "MCP") })
        {
            var button = BuildServiceToggle(key, label);
            _svcButtons[key] = button;
            services.Children.Add(button);
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(services, 1);
        grid.Children.Add(left);
        grid.Children.Add(services);

        return new Border
        {
            Height = ShellMetrics.StatusHeight,
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid,
        };
    }

    private Border BuildServiceToggle(string key, string label)
    {
        var palette = Ui.P;
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        var text = Ui.Text(label, 10, palette.Muted);
        var content = Ui.HStack(4);
        content.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(dot);
        content.Children.Add(text);
        var button = new Border
        {
            Height = 22,
            Padding = new Thickness(7, 0, 7, 0),
            CornerRadius = new CornerRadius(4),
            Background = palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
        button.PointerEntered += (_, _) => button.Background = palette.Hover;
        button.PointerExited += (_, _) => button.Background = palette.Transparent;
        button.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            {
                _ = RunSafeAsync(() => ToggleServiceAsync(key, label));
                e.Handled = true;
            }
        };
        ToolTip.SetTip(button, $"{label}：点击启停（二次确认）");
        ApplyServiceVisual(button, key);
        return button;
    }

    private bool IsServiceOn(string key) => key == "proxy" ? _shell.Capture.ProxyEnabled : _svcState.GetValueOrDefault(key);

    private void ApplyServiceVisual(Border button, string key)
    {
        var palette = Ui.P;
        var on = IsServiceOn(key);
        var content = (StackPanel)button.Child!;
        ((Border)content.Children[0]).Background = on ? palette.OkFg : palette.TagSlateFg;
        ((TextBlock)content.Children[1]).Foreground = on ? palette.AccentText : palette.Muted;
    }

    private async Task ToggleServiceAsync(string key, string label)
    {
        var on = IsServiceOn(key);
        var confirmed = await _ui.Dialogs.ConfirmAsync(
            "服务开关",
            $"{label}：{(on ? "停用" : "启用")}本地服务？（{label} 服务随桌面客户端启停）",
            _ui.Localization["action.confirm"],
            _ui.Localization["action.cancel"]).ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        if (key == "proxy")
        {
            _shell.Capture.ProxyEnabled = !on;
        }
        else
        {
            _svcState[key] = !on;
        }

        if (_svcButtons.TryGetValue(key, out var button))
        {
            ApplyServiceVisual(button, key);
        }

        UpdateChrome();
    }

    // ───────────────────────── 左侧选择列表（网卡 / 应用） ─────────────────────────

    private void TogglePicker()
    {
        _pickerCollapsed = !_pickerCollapsed;
        UpdatePicker();
    }

    private void UpdatePicker()
    {
        var palette = Ui.P;
        var page = _shell.Page;
        var show = _shell.IsChannelPage && page is ShellPage.Nic or ShellPage.App;
        _pickerHost.IsVisible = show;
        _pickerToggleBtn.Background = !_pickerCollapsed && show ? palette.AccentSoft : palette.Transparent;
        ToolTip.SetTip(_pickerToggleBtn, _pickerCollapsed ? "显示左侧列表" : "隐藏左侧列表，让抓包区更宽");
        if (!show)
        {
            return;
        }

        if (_pickerCollapsed)
        {
            _pickerHost.Width = ShellMetrics.PickerRailWidth;
            var count = page == ShellPage.Nic
                ? _shell.Capture.Interfaces.Count
                : _shell.Capture.RunningApps.Count;
            _pickerRailCount.Text = count.ToString(CultureInfo.InvariantCulture);
            var expand = ShellUi.IconButton("panel", page == ShellPage.Nic ? "显示网卡列表" : "显示应用列表", TogglePicker, size: 15);
            var stack = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(expand);
            stack.Children.Add(_pickerRailCount);
            ToolTip.SetTip(_pickerRailCount, page == ShellPage.Nic ? $"网卡 {count.ToString(CultureInfo.InvariantCulture)} 张" : $"应用 {count.ToString(CultureInfo.InvariantCulture)} 个");
            _pickerHost.Child = stack;
            return;
        }

        _pickerHost.Width = ShellMetrics.PickerWidth;
        _pickerHost.Child = page == ShellPage.Nic ? BuildNicPicker() : BuildAppPicker();
    }

    /// <summary>网卡选择列表（左栏卡片）：多选，抓包中点击热增删采集源（至少保留一张）。</summary>
    private Grid BuildNicPicker()
    {
        var palette = Ui.P;
        var capture = _shell.Capture;
        var capturing = capture.IsCapturing && !capture.IsAppMode;
        var header = PickerHeader("网卡列表", $"{capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture)} 张", () => _ = RunSafeAsync(() => capture.RefreshInterfacesAsync()));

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
            var nameRow = Ui.HStack(4);
            nameRow.Children.Add(Ui.Icon(iface.IsUp ? "pulse" : "stop", 11, iface.IsUp ? palette.OkFg : palette.Muted));
            nameRow.Children.Add(Ui.Text(iface.Name, 11.5, on ? palette.AccentText : palette.Text, on ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true));

            var subText = iface.Addresses.Count > 0
                ? string.Join(" · ", iface.Addresses.Take(2))
                : iface.Description is { Length: > 0 } description && !string.Equals(description, iface.Name, StringComparison.Ordinal)
                    ? description
                    : "无地址";

            var body = new StackPanel { Spacing = 1 };
            body.Children.Add(nameRow);
            body.Children.Add(Ui.Text(subText, 10, palette.Muted, ellipsis: true));

            Control? trailing = null;
            if (iface.IsPrimary)
            {
                trailing = PickerTag("主选", false);
            }
            else if (!iface.IsUp)
            {
                trailing = PickerTag("离线", true);
            }

            var row = PickerRow(on, () => _ = RunSafeAsync(() => capture.ToggleInterfaceDuringCaptureAsync(captured)), body, trailing);
            ToolTip.SetTip(row, iface.Description is { Length: > 0 } tipDescription && !string.Equals(tipDescription, iface.Name, StringComparison.Ordinal)
                ? $"{iface.Name} · {tipDescription}{(capturing ? " · 抓包中可热增删" : string.Empty)}"
                : $"{iface.Name}{(capturing ? " · 抓包中可热增删" : string.Empty)}");
            list.Children.Add(row);
        }

        if (capture.Interfaces.Count == 0)
        {
            list.Children.Add(PickerEmpty("未发现可抓包接口（需要 Npcap + 管理员权限）"));
        }

        return PickerLayout(header, list);
    }

    /// <summary>应用选择列表（左栏卡片）：未抓包时单选，抓包中点击勾选/取消目标（热更新）。</summary>
    private Grid BuildAppPicker()
    {
        var palette = Ui.P;
        var capture = _shell.Capture;
        var bar = _shell.TargetsBar;
        var header = PickerHeader(
            "应用列表",
            $"运行中 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个",
            () => _ = RunSafeAsync(() => capture.RefreshAppsAsync()),
            extra: ShellUi.IconButton("plus", "获取系统进程：选择更多程序", () => _ = RunSafeAsync(PickStartupAppsAsync), size: 13));

        var searchBox = new TextBox
        {
            Text = _appFilter,
            PlaceholderText = "搜索应用名 / PID / 路径",
            FontSize = 11,
            Background = palette.Transparent,
            Foreground = palette.Text,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        searchBox.TextChanged += (_, _) =>
        {
            var text = searchBox.Text ?? string.Empty;
            if (string.Equals(_appFilter, text, StringComparison.Ordinal))
            {
                return;
            }

            _appFilter = text;
            RefreshAppPickerList();
        };
        var searchRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 5,
            Height = 28,
            Margin = new Thickness(8, 4, 8, 4),
        };
        var searchIcon = Ui.Icon("search", 13, palette.Muted);
        Grid.SetColumn(searchIcon, 0);
        Grid.SetColumn(searchBox, 1);
        searchRow.Children.Add(searchIcon);
        searchRow.Children.Add(searchBox);
        var searchField = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            Margin = new Thickness(8, 4, 8, 4),
            Child = searchRow,
        };

        _appPickerList = new StackPanel { Spacing = 2, Margin = new Thickness(6, 0, 6, 6) };
        var scroll = new ScrollViewer
        {
            Content = _appPickerList,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        RefreshAppPickerList();
        _ = bar;

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 2,
        };
        Grid.SetRow(header, 0);
        Grid.SetRow(searchField, 1);
        Grid.SetRow(scroll, 2);
        grid.Children.Add(header);
        grid.Children.Add(searchField);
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

            var body = new StackPanel { Spacing = 1 };
            body.Children.Add(top);
            if (!string.IsNullOrWhiteSpace(app.Path))
            {
                body.Children.Add(Ui.Text(app.Path, 9.5, palette.Muted, ellipsis: true));
            }

            var row = PickerRow(selected, onClick, body);
            ToolTip.SetTip(row, app.Path is { Length: > 0 } path ? $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)} · {path}" : $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)}");
            _appPickerList.Children.Add(row);
        }
    }

    private Grid PickerHeader(string title, string countText, Action onRefresh, Control? extra = null)
    {
        var palette = Ui.P;
        var titleText = Ui.Text(title, 11.5, palette.Text, FontWeight.SemiBold);
        var countTextBlock = Ui.Text(countText, 10, palette.Muted);
        var refresh = ShellUi.IconButton("refresh", "刷新列表", onRefresh, size: 13);
        refresh.Width = 24;
        refresh.Height = 24;
        var hide = ShellUi.IconButton("panel", "隐藏列表（收起左侧栏）", TogglePicker, size: 13);
        hide.Width = 24;
        hide.Height = 24;
        var acts = Ui.HStack(1);
        if (extra is not null)
        {
            if (extra is Border border)
            {
                border.Width = 24;
                border.Height = 24;
            }

            acts.Children.Add(extra);
        }

        acts.Children.Add(refresh);
        acts.Children.Add(hide);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 5, Height = 36, Margin = new Thickness(8, 0, 4, 0) };
        Grid.SetColumn(titleText, 0);
        Grid.SetColumn(countTextBlock, 1);
        Grid.SetColumn(acts, 3);
        grid.Children.Add(titleText);
        grid.Children.Add(countTextBlock);
        grid.Children.Add(acts);
        return grid;
    }

    private static Grid PickerLayout(Control header, StackPanel list)
    {
        var scroll = new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(6, 0, 6, 6),
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(header, 0);
        Grid.SetRow(scroll, 1);
        grid.Children.Add(header);
        grid.Children.Add(scroll);
        return grid;
    }

    private static Border PickerRow(bool selected, Action onClick, Control body, Control? trailing = null)
    {
        var palette = Ui.P;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6 };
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
            bg: selected ? palette.AccentSoft : palette.Transparent,
            hover: selected ? palette.AccentSoft : palette.Hover,
            border: selected ? palette.Accent : null,
            radius: 6,
            padding: new Thickness(6, 5, 6, 5));
    }

    private static Border PickerTag(string text, bool off)
    {
        var palette = Ui.P;
        return new Border
        {
            Height = 16,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(3),
            Background = off ? palette.TagSlateBg : palette.AccentSoft,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(text, 9, off ? palette.TagSlateFg : palette.AccentText, FontWeight.SemiBold),
        };
    }

    private static TextBlock PickerEmpty(string text)
    {
        var block = Ui.Text(text, 11, Ui.P.Muted);
        block.TextWrapping = TextWrapping.Wrap;
        block.LineHeight = 16;
        block.Margin = new Thickness(4, 8, 4, 4);
        return block;
    }

    // ───────────────────────── 页面切换与刷新 ─────────────────────────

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
        _topBar.IsVisible = channel;
        _toolHost.IsVisible = channel;
        _dockHost.IsVisible = channel && !_dockCollapsed;
        CloseMenu();
        if (channel)
        {
            foreach (var (mode, bar) in _toolbars)
            {
                bar.IsVisible = page switch
                {
                    ShellPage.Nic => mode == "nic",
                    ShellPage.App => mode == "app",
                    _ => mode == "web",
                };
            }

            UpdatePicker();
            if (!_dockCollapsed)
            {
                RebuildDock();
            }

            UpdateToolbar();
        }
        else
        {
            _pickerHost.IsVisible = false;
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
            entry.Label.Foreground = on ? palette.Text : palette.Muted;
            entry.Label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            entry.Indicator.IsVisible = on;
            if (entry.Live is not null)
            {
                var live = entry.Channel switch
                {
                    "nic" => _shell.Capture.IsCapturing && !_shell.Capture.IsAppMode,
                    "app" => _shell.Capture.IsCapturing && _shell.Capture.IsAppMode,
                    _ => false,
                };
                entry.Live.Background = live ? palette.OkFg : palette.TagSlateFg;
            }
        }

        if (_nav.TryGetValue(ShellPage.Sessions, out var sessions) && sessions.Badge is not null)
        {
            sessions.Badge.Text = _shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void UpdateToolbar()
    {
        foreach (var entry in _toolButtons)
        {
            entry.Button.SetEnabled(entry.Enabled());
            if (entry.On is not null)
            {
                entry.Button.SetOn(entry.On());
            }
        }
    }

    private void UpdateStatusBar() => UpdateChrome();

    private void OnDisplayedCountChanged()
    {
        if (_shell.IsChannelPage)
        {
            UpdateChrome();
        }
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
            var channel = page switch
            {
                ShellPage.App => "应用通道",
                ShellPage.Web => "Web 通道",
                ShellPage.Nic => "网卡通道",
                _ => _shell.Capture.LastCaptureChannel,
            };

            UpdateSessionButton(page, capturing, channel, palette);
            UpdateTargetSummary(page, capturing, channel, palette);
            ApplyNav();

            // 状态栏
            _statusDot.Background = capturing ? palette.OkFg : palette.TagSlateFg;
            var packets = page == ShellPage.Web ? _shell.Library.PacketRows : _shell.Capture.Packets;
            var displayed = page switch
            {
                ShellPage.Nic => _nicPage.DisplayedCount,
                ShellPage.App => _appPage.DisplayedCount,
                ShellPage.Web => _webPage.DisplayedCount,
                _ => packets.Count,
            };
            var blocked = 0;
            var modified = 0;
            var sent = 0;
            long totalBytes = 0;
            foreach (var packet in packets)
            {
                totalBytes += packet.CapturedLength;
                if (packet.Verdict == PacketVerdict.Blocked)
                {
                    blocked++;
                }
                else if (packet.Verdict == PacketVerdict.Modified)
                {
                    modified++;
                }
                else if (packet.Verdict == PacketVerdict.None)
                {
                    sent++;
                }
            }

            if (page == ShellPage.Nic)
            {
                var nics = _shell.Capture.SelectedInterfaces.Count > 0
                    ? string.Join(" + ", _shell.Capture.SelectedInterfaces.Select(item => item.Name))
                    : "未选网卡";
                _statusCapture.Text = $"{(capturing ? "抓包中" : "已停止")} · {channel}";
                _statusCounts.Text = $"数据包总数：{packets.Count.ToString(CultureInfo.InvariantCulture)} 个";
                _statusDisplay.Text = $"总字节数：{totalBytes.ToString(CultureInfo.InvariantCulture)} · 显示 {displayed.ToString(CultureInfo.InvariantCulture)} · {nics}";
                _statusDisplay.IsVisible = true;
                _statusBlocked.IsVisible = false;
                _statusModified.IsVisible = false;
                _statusSent.IsVisible = false;
            }
            else
            {
                _statusCapture.Text = $"当前配置：默认配置 · {(capturing ? "抓包中" : "已停止")} · {channel}";
                _statusCounts.Text = $"已捕获 {packets.Count.ToString(CultureInfo.InvariantCulture)}";
                _statusDisplay.Text = $"已显示 {displayed.ToString(CultureInfo.InvariantCulture)}";
                _statusDisplay.IsVisible = true;
                _statusBlocked.Text = $"已拦截 {blocked.ToString(CultureInfo.InvariantCulture)}";
                _statusModified.Text = $"已修改 {modified.ToString(CultureInfo.InvariantCulture)}";
                _statusSent.Text = $"已发送 {sent.ToString(CultureInfo.InvariantCulture)}";
                _statusBlocked.IsVisible = true;
                _statusModified.IsVisible = true;
                _statusSent.IsVisible = true;
            }

            foreach (var (key, button) in _svcButtons)
            {
                ApplyServiceVisual(button, key);
            }

            if (_shell.IsChannelPage)
            {
                UpdateToolbar();
            }

            if (!_dockCollapsed && _shell.IsChannelPage)
            {
                RebuildDockFoot();
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void RebuildDockFoot()
    {
        if (_dockHost.Child is not Grid grid || grid.Children.Count < 4 || grid.Children[3] is not Border foot || foot.Child is not Grid footGrid || footGrid.Children.Count < 3)
        {
            return;
        }

        if (footGrid.Children[2] is TextBlock text)
        {
            text.Text = _shell.Capture.IsCapturing ? "采集运行中" : "采集已停止";
        }
    }

    private void UpdateSessionButton(ShellPage page, bool capturing, string channel, UiPalette palette)
    {
        _sessTags.Children.Clear();
        if (page == ShellPage.Web)
        {
            var session = _shell.Library.SelectedSession;
            _sessDot.Background = session is null ? palette.TagSlateFg : palette.OkFg;
            _sessName.Text = session?.Name ?? "未选择会话";
            _sessTags.Children.Add(ShellUi.Pill("Web 通道"));
            _sessTags.Children.Add(session is null ? ShellUi.Pill("未选择") : ShellUi.Pill("只读", warn: true));
            return;
        }

        _sessDot.Background = capturing ? palette.OkFg : palette.TagSlateFg;
        _sessName.Text = _shell.Capture.SessionId is { } id ? $"抓包会话 #{id.ToString(CultureInfo.InvariantCulture)}" : "未开始会话";
        _sessTags.Children.Add(ShellUi.Pill(channel));
        _sessTags.Children.Add(capturing ? ShellUi.Pill("抓包中") : ShellUi.Pill("已停止"));
    }

    private void UpdateTargetSummary(ShellPage page, bool capturing, string channel, UiPalette palette)
    {
        var capture = _shell.Capture;
        string main;
        string sub;
        var muted = false;
        switch (page)
        {
            case ShellPage.Nic:
            {
                var selected = capture.SelectedInterfaces;
                muted = selected.Count == 0;
                main = selected.Count switch
                {
                    0 => "未选网卡：在左侧列表点击选择",
                    1 => selected[0].Addresses.Count == 0
                        ? $"{selected[0].Name} · {selected[0].Id}"
                        : $"{selected[0].Name} · {string.Join(" · ", selected[0].Addresses.Take(2))}",
                    _ => $"已选 {selected.Count.ToString(CultureInfo.InvariantCulture)} 张：{string.Join(" + ", selected.Select(item => item.Name))}",
                };
                var bpf = string.IsNullOrWhiteSpace(capture.BpfFilter) ? "无" : capture.BpfFilter;
                sub = $"{capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture)} 张网卡 · BPF {bpf}{(capturing ? " · " + capture.StatisticsText : string.Empty)}";
                _tbActionHost.Content = ShellUi.IconButton("sliders", "网卡与捕获过滤器（配置中心）", () => _ui.Navigation.Navigate(ShellPage.Config));
                _tbActionHost.IsVisible = true;
                break;
            }
            case ShellPage.App:
            {
                var bar = _shell.TargetsBar;
                if (bar.IsActive)
                {
                    var targets = bar.Chips.Count == 0
                        ? "等待首个目标…"
                        : $"目标 {bar.Chips.Count.ToString(CultureInfo.InvariantCulture)} 个：{string.Join("、", bar.Chips.Take(4).Select(chip => chip.InstanceCount > 1 ? $"{chip.Name} ×{chip.InstanceCount.ToString(CultureInfo.InvariantCulture)}" : chip.Name))}{(bar.Chips.Count > 4 ? " 等" : string.Empty)}";
                    main = $"抓包中 · {targets}";
                    var bad = bar.StatusText.StartsWith("失败：", StringComparison.Ordinal);
                    sub = bad ? bar.StatusText : bar.IsUpdating ? "目标更新中…" : bar.AttributionSummaryText;
                    if (bar.Warning is { Length: > 0 } warning)
                    {
                        sub = $"{sub} · 警告：{warning}";
                    }
                }
                else
                {
                    var selected = capture.SelectedApp;
                    muted = !capture.HasAppSelection && selected is null;
                    main = capture.HasAppSelection
                        ? capture.AppSelectionText
                        : selected is null
                            ? "未选择目标应用：点「获取进程」选择程序"
                            : $"已选 {selected.Name}（PID {selected.Pid.ToString(CultureInfo.InvariantCulture)}）";
                    sub = $"运行中应用 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个 · 归属 推断（按目标应用）";
                }

                _tbActionHost.Content = ShellUi.IconButton("apps", "获取系统进程：选择一个或多个程序", () => _ = RunSafeAsync(PickStartupAppsAsync));
                _tbActionHost.IsVisible = true;
                break;
            }
            case ShellPage.Web:
            {
                var session = _shell.Library.SelectedSession;
                main = $"Web 代理 · {capture.ProxyPortText}";
                sub = $"代理 {(capture.ProxyEnabled ? "开" : "关")} · 系统代理 {(capture.SystemProxyEnabled ? "开" : "关")} · 会话 {_shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture)} 个{(session is null ? string.Empty : " · " + session.Name)}";
                _tbActionHost.Content = ShellUi.IconButton("gear", "代理设置（配置中心）", () => _ui.Navigation.Navigate(ShellPage.Config));
                _tbActionHost.IsVisible = true;
                break;
            }
            default:
            {
                main = page switch
                {
                    ShellPage.Diag => "归属诊断",
                    ShellPage.WeChat => "微信与小程序",
                    ShellPage.Sessions => "会话管理",
                    ShellPage.Toolbox => "协议工具箱",
                    ShellPage.Config => "配置中心",
                    ShellPage.Panels => "面板工作台",
                    _ => "插件中心",
                };
                sub = "NetLens 桌面 · 本地处理";
                _tbActionHost.IsVisible = false;
                break;
            }
        }

        _tbMain.Text = main;
        _tbMain.Foreground = muted ? palette.Muted : palette.Text;
        _tbMain.FontWeight = muted ? FontWeight.Normal : FontWeight.SemiBold;
        _tbSub.Text = sub;
    }

    // ───────────────────────── 命令面板 ─────────────────────────

    private List<PaletteCommand> BuildPaletteCommands()
    {
        var commands = new List<PaletteCommand>
        {
            new("跳转页面", "page:workspace", "抓包工作台", "网卡通道 · easytshark 布局", "pulse", "page workspace nic", () => _ui.Navigation.Navigate(ShellPage.Nic)),
            new("跳转页面", "page:apps", "应用抓包", "应用通道 · 进程定向抓包", "apps", "page apps app", () => _ui.Navigation.Navigate(ShellPage.App)),
            new("跳转页面", "page:web", "Web 抓包", "Web 通道 · 本地代理 + HTTPS 解密", "share", "page web", () => _ui.Navigation.Navigate(ShellPage.Web)),
            new("跳转页面", "page:diag", "归属诊断", "归属质量分布与组件状态", "diag", "page diag", () => _ui.Navigation.Navigate(ShellPage.Diag)),
            new("跳转页面", "page:wechat", "微信与小程序", "§32 专项工作台", "cube", "page wechat", () => _ui.Navigation.Navigate(ShellPage.WeChat)),
            new("跳转页面", "page:panels", "面板工作台", "工作区 20+ 面板集中入口", "panel", "page panels workspace", () => _ui.Navigation.Navigate(ShellPage.Panels)),
            new("跳转页面", "page:toolbox", "协议工具箱", "编解码 / 校验 / 时间戳等工具", "sliders", "page toolbox", () => _ui.Navigation.Navigate(ShellPage.Toolbox)),
            new("跳转页面", "page:plugins", "插件中心", "插件安装与状态", "cube", "page plugins", () => _ui.Navigation.Navigate(ShellPage.Plugins)),
            new("跳转页面", "page:sessions", "会话管理", "切换 / 新建 / 导出会话", "clock", "page sessions", () => _ui.Navigation.Navigate(ShellPage.Sessions)),
            new("跳转页面", "page:config", "配置中心", "捕获 / 代理 / 外观 / 快捷键 F4", "gear", "page config", () => _ui.Navigation.Navigate(ShellPage.Config)),
        };

        foreach (var panel in WorkspacePanelCatalog.Descriptors)
        {
            var id = panel.Id;
            var groupLabel = WorkspacePanelCatalog.GroupLabel(panel.Group);
            commands.Add(new PaletteCommand(
                "打开面板",
                $"panel:{id}",
                panel.Title,
                $"{groupLabel} · 右侧功能坞",
                string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey,
                $"panel {id} {panel.Group}",
                () => OpenDockPanel(id)));
        }

        commands.AddRange(
        [
            new("常用动作", "act:capture-start", "开始 / 继续抓包", "启动当前通道采集 F5", "play", "start capture f5", () => _ = RunSafeAsync(() => _shell.Capture.StartAsync())),
            new("常用动作", "act:capture-stop", "停止抓包", "停止当前通道采集 F6", "stop", "stop capture f6", () => _ = RunSafeAsync(() => _shell.Capture.StopAsync())),
            new("常用动作", "act:capture-pause", "挂机（暂停采集）", "会话与已捕获包保持", "pulse", "pause", () => _ = RunSafeAsync(() => _shell.Capture.StopAsync())),
            new("常用动作", "act:capture-restart", "重新开始", "清空本通道当前会话并重新采集 F7", "refresh", "restart f7", () => _ = RunSafeAsync(() => _shell.Capture.RestartAsync())),
            new("常用动作", "act:capture-clear", "清空当前会话", "清空本通道当前会话的包", "x", "clear", () => _ = RunSafeAsync(ClearPacketsAsync)),
            new("常用动作", "dialog:nic", "捕获过滤…", "网卡与 BPF 捕获过滤器", "sliders", "nic bpf filter", () => _ui.Navigation.Navigate(ShellPage.Config)),
            new("常用动作", "dialog:procs", "获取系统进程", "选择应用抓包目标进程", "apps", "process app", () => _ = RunSafeAsync(PickStartupAppsAsync)),
            new("常用动作", "dialog:proxy", "代理设置", "Web 通道代理监听与上游", "gear", "proxy web", () => _ui.Navigation.Navigate(ShellPage.Config)),
            new("常用动作", "dialog:sessions", "会话管理", "切换 / 新建 / 导出会话", "clock", "session", () => _ui.Navigation.Navigate(ShellPage.Sessions)),
            new("常用动作", "dialog:config", "配置中心", "捕获 / 代理 / 外观 / 快捷键 F4", "gear", "config f4", () => _ui.Navigation.Navigate(ShellPage.Config)),
            new("常用动作", "act:sess-new", "新建会话", "在当前通道新建会话并开始采集", "plus", "new session", () => _ = RunSafeAsync(() => _shell.Capture.StartAsync())),
            new("常用动作", "act:sess-save", "保存当前会话", "落盘（append-only + Checkpoint）", "check", "save session", () => _ui.Navigation.Navigate(ShellPage.Sessions)),
            new("常用动作", "act:sess-export", "导出当前会话", "按存储配置导出当前通道会话", "share", "export session", () => _ = RunSafeAsync(ExportCurrentAsync)),
            new("常用动作", "act:toggle-picker", "显示 / 隐藏左侧列表", "把宽度让给抓包区（网卡 / 应用页）", "panel", "picker list", TogglePicker),
            new("常用动作", "act:txn-batch", "切换批量解码", "应用 / Web 通道：封包列表 ↔ 批量解码", "cube", "batch decode", ToggleBatchFromPalette),
            new("常用动作", "act:bin", "打开字节查看器", "当前包的 Hex / 文本双栏视图 Ctrl+Shift+B", "search", "hex bin viewer", ToggleInspectFromPalette),
            new("常用动作", "act:theme", "切换主题（亮色 / 暗色 / 跟随系统）", "三态循环切换", "sun", "theme dark light system", () => _ = RunSafeAsync(CycleThemeAsync)),
            new("常用动作", "act:dock-open", "展开右侧功能坞", "显示当前面板", "panel", "dock open", () => SetDock(true)),
            new("常用动作", "act:dock-close", "收起右侧功能坞", "隐藏当前面板", "x", "dock close", () => SetDock(false)),
        ]);
        return commands;
    }

    private void OnPaletteRun(PaletteCommand command) => command.Invoke();

    private void OnPaletteOpenChanged()
    {
        if (_palette.IsOpen)
        {
            CloseMenu();
        }
    }

    private void TogglePalette()
    {
        if (_palette.IsOpen)
        {
            _palette.Close();
        }
        else
        {
            _palette.Open();
        }
    }

    private void ToggleBatchFromPalette()
    {
        if (_shell.Page == ShellPage.Web)
        {
            _webPage.ToggleBatch();
            return;
        }

        if (_shell.Page != ShellPage.App)
        {
            _shell.Navigate(ShellPage.App);
        }

        _appPage.ToggleBatch();
    }

    private void ToggleInspectFromPalette()
    {
        switch (_shell.Page)
        {
            case ShellPage.Nic:
                _nicPage.ToggleInspect();
                break;
            case ShellPage.App:
                _appPage.ToggleInspect();
                break;
            case ShellPage.Web:
                _webPage.ToggleInspect();
                break;
            default:
                _shell.Navigate(ShellPage.Nic);
                break;
        }
    }

    // ───────────────────────── 对话框与外部动作 ─────────────────────────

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
        AddShortcut(Key.K, KeyModifiers.Control, "Ctrl+K", "命令面板", TogglePalette);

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
        if (_palette.IsOpen && _palette.HandleKey(e))
        {
            return;
        }

        if (e.Key == Key.Escape && _openMenuPopup is not null)
        {
            CloseMenu();
            e.Handled = true;
            return;
        }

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

        var position = Position;
        var next = new MainWindow(_shell, _ui)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = position,
        };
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

        // 范围事件可能来自抓包线程、统计刷新来自 UI 轮询：统一投递到 UI 线程刷新顶栏摘要。
        // 只有目标范围相关变化才重建左侧列表（统计 / 状态文本每 500ms 刷新，重建会打断搜索框输入）。
        var rebuildPicker = e.PropertyName is nameof(CaptureTargetsBarViewModel.Chips)
            or nameof(CaptureTargetsBarViewModel.IsActive)
            or nameof(CaptureTargetsBarViewModel.IncludeChildren)
            or nameof(CaptureTargetsBarViewModel.IncludeFutureInstances);
        _ui.Dispatcher.Post(() =>
        {
            UpdateChrome();
            if (rebuildPicker)
            {
                UpdatePicker();
            }
        });
    }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.SessionId) or nameof(CaptureViewModel.StatisticsText))
        {
            // 抓包开始 / 结束会改变左侧列表的提示语义（可热增删 / 仅改选择）。
            if (e.PropertyName == nameof(CaptureViewModel.IsCapturing) && _shell.Page is (ShellPage.Nic or ShellPage.App))
            {
                UpdatePicker();
            }

            UpdateChrome();
            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.SelectedInterface) or nameof(CaptureViewModel.SelectedInterfaces) or nameof(CaptureViewModel.SelectedApp) or nameof(CaptureViewModel.SelectedMode) or nameof(CaptureViewModel.DriverText) or nameof(CaptureViewModel.HasAppSelection))
        {
            if (_shell.IsChannelPage)
            {
                UpdatePicker();
            }

            UpdateChrome();
        }
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SelectedSession) or nameof(MainViewModel.CurrentSessionId) or nameof(MainViewModel.StatusText))
        {
            UpdateChrome();
        }
    }

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateChrome();

    private void OnInterfacesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.Nic)
        {
            UpdatePicker();
            UpdateChrome();
        }
    }

    private void OnAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.App)
        {
            UpdatePicker();
            UpdateChrome();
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

    private sealed record RailEntry(Border Root, TextBlock Label, Border Indicator, Border? Live, TextBlock? Badge, string? Channel);

    private sealed record ToolEntry(string Mode, ShellToolButton Button, Func<bool> Enabled, Func<bool>? On);
}
