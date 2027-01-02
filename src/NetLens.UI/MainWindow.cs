namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Workspaces;
using NetLens.UI.Services;

/// <summary>
/// 主窗口（原型桌面外壳 §26.2 / §29.10，v3.13 布局 / MVVM §30.1）：
/// 64px 图标轨导航 + 42px 合并顶栏（会话按钮 + 目标摘要两行 + 通道入口 / 命令面板 / 列表显隐 / 配置 / 主题三态 / 强调色预设）+
/// 38px 单行工具栏（当前通道采集动作 + 右侧七分组面板二级菜单）+ 工作台（左侧选择列表卡片 + 页面 + 可收起右侧功能坞）+ 28px 状态栏（计数 + 服务开关）。
/// 纯视图：所有状态、命令与投影来自 <see cref="ShellChromeViewModel"/>（及其子视图模型），本类只构建控件树、
/// 绑定属性变化、把输入转发给视图模型命令，并在关闭时释放绑定与页面订阅。
/// </summary>
public sealed class MainWindow : Window, IDisposable
{
    private readonly ShellChromeViewModel _chrome;
    private readonly ShellViewModel _shell;
    private readonly UiServices _ui;
    private readonly BindingScope _scope = new();
    private bool _disposed;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dictionary<ShellPage, Control> _pageRoots = [];
    private readonly CapturePage _nicPage;
    private readonly TxnWorkbenchPage _appPage;
    private readonly TxnWorkbenchPage _webPage;
    private readonly LibraryPage _libraryPage;
    private readonly PanelWorkbenchPage _panelsPage;
    private readonly WeChatPage _weChatPage;
    private readonly PluginCenterPage? _pluginCenterPage;
    private readonly CommandPalette _palette;
    private readonly LayoutTransformControl _zoomHost;
    private double _zoom = 1.0;
    private readonly Border _rail;
    private readonly Border _topBar;
    private readonly Border _pickerHost;
    private readonly Border _dockHost;
    private readonly Grid _toolHost;
    private readonly Border _statusBar;
    private readonly Dictionary<(string Mode, string Group), Border> _menuAnchors = [];
    private readonly List<ShortcutEntry> _shortcuts = [];

    // 顶栏
    private Border _sessButton = null!;
    private Border _sessDot = null!;
    private TextBlock _sessName = null!;
    private StackPanel _sessTags = null!;
    private TextBlock _tbMain = null!;
    private TextBlock _tbSub = null!;
    private ContentControl _tbActionHost = null!;
    private Border _pickerToggleBtn = null!;
    private Border _themeBtn = null!;
    private StackPanel _accentRow = null!;

    // 左侧选择列表
    private TextBlock _pickerTitle = null!;
    private TextBlock _pickerCount = null!;
    private Border _pickerPickAppsBtn = null!;
    private Border _pickerSearchField = null!;
    private TextBox _pickerSearch = null!;
    private StackPanel _pickerList = null!;
    private Grid _pickerGrid = null!;
    private StackPanel _pickerRail = null!;
    private TextBlock _pickerRailCount = null!;
    private Border _pickerExpandBtn = null!;
    private bool _pickerSyncing;

    // 状态栏
    private Border _statusDot = null!;
    private TextBlock _statusCapture = null!;
    private TextBlock _statusCounts = null!;
    private TextBlock _statusDisplay = null!;
    private TextBlock _statusBlocked = null!;
    private TextBlock _statusModified = null!;
    private TextBlock _statusSent = null!;
    private TextBlock _statusRight = null!;

    // 面板分组二级菜单弹层
    private Popup? _menuPopup;
    private string? _menuPopupGroup;

    /// <summary>构造主窗口并绑定外壳视图模型。</summary>
    /// <param name="chrome">外壳视图模型（图标轨 / 顶栏 / 工具栏 / 状态栏 / 选择列表 / 功能坞 / 命令面板）。</param>
    /// <param name="ui">界面服务聚合（快捷键注册 / 主题刷新等，§30.3）。</param>
    internal MainWindow(ShellChromeViewModel chrome, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        ArgumentNullException.ThrowIfNull(ui);
        _chrome = chrome;
        _shell = chrome.Shell;
        _ui = ui;
        DataContext = chrome;
        Title = ui.Localization["app.title"];
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NetLens.UI/Assets/netlens.png")));
        Width = 1300;
        Height = 730;
        MinWidth = 1120;
        MinHeight = 640;
        Background = Ui.P.Bg;

        _nicPage = new CapturePage(chrome.Nic, this);
        _appPage = new TxnWorkbenchPage(chrome.App, this);
        _webPage = new TxnWorkbenchPage(chrome.Web, this);
        var diagPage = new DiagPage(_shell.Capture, _shell.Library, ui.Dispatcher, _shell.AttributionDiagnostics);
        _weChatPage = new WeChatPage(_shell.WeChat, this, ui);
        _libraryPage = new LibraryPage(_shell.Library, this, ui);
        var toolboxPage = new ToolboxPage(_shell, this);
        // 面板工作台先于配置中心构造：把工作区 20 面板登记进 ui.Panels，配置中心才能统一开关显隐
        _panelsPage = new PanelWorkbenchPage(_shell, this, ui, _shell.Panels);
        _pluginCenterPage = _shell.PluginCenter is { } pluginCenter ? new PluginCenterPage(this, pluginCenter) : null;
        var configPage = new ConfigPage(_shell.Capture, this, ui);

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
        _topBar = BuildTopBar();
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

        // 右侧功能坞（默认收起；工具栏分组菜单 / 查询行「工具」展开）。
        // 宽度由 UpdateDockWidth 按窗口宽度与实际坞宽记忆值计算：未拖拽时随窗口放大，拖拽后固定。
        _dockHost = new Border
        {
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ShellMetrics.CardRadius),
            ClipToBounds = true,
            Margin = new Thickness(10, 8, 10, 8),
            IsVisible = false,
        };

        _statusBar = BuildStatusBar();
        BuildPicker();
        _palette = new CommandPalette(chrome.Palette);
        // 缩放包在根内容外层：整体布局随档位缩放，自绘字节视图也跟随视觉变换
        _zoomHost = new LayoutTransformControl { Child = BuildContent() };
        Content = _zoomHost;
        _zoom = UiZoom.Load();
        ApplyZoom(_zoom);
        UpdateDockWidth();
        SizeChanged += (_, _) => UpdateDockWidth();

        BindChrome();

        _chrome.RecreateRequested += OnRecreateRequested;

        // 抓包进行中每 500ms 拉一次新包：抓包线程只计数，表格更新永远在 UI 线程
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await _chrome.PollAsync();
        Loaded += async (_, _) =>
        {
            _pollTimer.Start();
            await _chrome.LoadAsync();
            await RestoreLastDetailAsync();
        };
        Closed += (_, _) =>
        {
            _pollTimer.Stop();
            _chrome.RecreateRequested -= OnRecreateRequested;
            CloseMenuPopup();
            Dispose();
        };

        RegisterShortcuts();
        _ui.Notifications.Notified += OnNotified;
    }

    private readonly StackPanel _toastHost = new()
    {
        Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 16, 34),
        IsHitTestVisible = false,
    };

    /// <summary>释放窗口持有的绑定作用域与页面订阅（窗口重建后旧窗必须断开，否则会留住已关闭窗口的控件树）。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ui.Notifications.Notified -= OnNotified;
        _scope.Dispose();
        _palette.Dispose();
        _nicPage.Dispose();
        _appPage.Dispose();
        _webPage.Dispose();
    }

    /// <summary>外壳视图模型（供页面导航）。</summary>
    internal ShellViewModel Shell => _shell;

    /// <summary>切换右侧功能坞显隐（工具栏「工具」/ 查询行「工具」/ 命令面板共用）。</summary>
    internal void ToggleDock() => _chrome.ToggleDockCommand.Execute(null);

    /// <summary>窗口级异常兜底（旧页面兼容入口，转发给外壳命令服务）：写回当前页的状态文本并统一呈现（§30.3 IUiErrorPresenter）。</summary>
    /// <param name="action">要执行的动作。</param>
    internal Task RunSafeAsync(Func<Task> action) => _chrome.Commands.RunSafeAsync(action);

    /// <summary>上下文菜单用例（§24：包行 / 载荷选区右键菜单模型的构建入口；未接入时为 <c>null</c>）。</summary>
    internal NetLens.Application.UseCases.ShowContextMenuUseCase? ContextMenus => _ui.ContextMenus;

    /// <summary>通知中心（页面经宿主提示而不是自己弹窗）。</summary>
    internal INotificationService Notifications => _ui.Notifications;

    /// <summary>包书签用例（F59：右键菜单切换 / 读取书签状态；未接入时为 <c>null</c>）。</summary>
    internal NetLens.Application.UseCases.ManagePacketBookmarksUseCase? Bookmarks => _ui.Bookmarks;

    /// <summary>保存文本文件：弹保存框（扩展名过滤）→ UTF-8（无 BOM）写盘；取消或失败返回 <c>null</c>。</summary>
    /// <param name="title">保存框标题。</param>
    /// <param name="extensions">扩展名过滤（如 <c>".pem"</c>）。</param>
    /// <param name="content">文本内容。</param>
    internal async Task<string?> SaveTextFileAsync(string title, IReadOnlyList<string> extensions, string content)
    {
        try
        {
            var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions(title, extensions)).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            await File.WriteAllTextAsync(path, content, new System.Text.UTF8Encoding(false)).ConfigureAwait(true);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiClipboardOrPickerFailed, $"写入文件失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>复制文本到剪贴板（工具箱与详情坞用；失败提示而不静默，UI 规范 §30.7）。</summary>
    /// <param name="text">待复制文本。</param>
    internal async Task CopyAsync(string text)
    {
        _ = await _chrome.Commands.CopyAsync(text).ConfigureAwait(true);
    }

    /// <summary>把字节保存成 .bin（详情坞字节视图「导出 .bin」用）；取消返回 <c>null</c>。</summary>
    /// <param name="bytes">字节。</param>
    internal Task<string?> SaveBytesAsync(byte[] bytes) => _chrome.Commands.SaveBytesAsync(bytes);

    /// <summary>把指定包载荷按格式导出为文本/原始字节文件（详情坞「导出包载荷」用）；取消或失败返回 <c>null</c>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="format">载荷导出格式。</param>
    internal Task<string?> ExportPacketPayloadAsync(long packetId, PayloadExportFormat format) =>
        _chrome.Commands.ExportPacketPayloadAsync(packetId, format);

    /// <summary>按会话打开追踪流窗口（工具栏 / 右键菜单 / 快捷键共用）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    internal void OpenFollow(long sessionId) => _chrome.Commands.OpenFollow(sessionId);

    /// <summary>打开改包 / 封包 / 回抓验证对话框（F129：工具栏与包 / 请求行右键菜单共用）。</summary>
    /// <param name="packetId">源包 ID。</param>
    /// <param name="sequence">源包序号（标题展示）。</param>
    /// <param name="sessionId">源包所属会话 ID（可空）。</param>
    /// <param name="flow">五元组文本（预填目标主机端口；可空）。</param>
    internal void OpenModify(long packetId, long sequence, long? sessionId, string? flow) =>
        _chrome.Commands.OpenModify(packetId, sequence, sessionId, flow);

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
        var next = new MainWindow(_chrome, _ui)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = position,
        };
        desktop.MainWindow = next;
        next.Show();
        Close();
    }

    // ───────────────────────── 绑定：外壳视图模型 → 控件 ─────────────────────────

    private void BindChrome()
    {
        var chrome = _chrome;
        var picker = chrome.Picker;

        _scope.Watch(chrome, nameof(ShellChromeViewModel.Page), () => ApplyPage(chrome.Page));
        _scope.Watch(chrome, nameof(ShellChromeViewModel.IsChannelPage), () =>
        {
            _topBar.IsVisible = chrome.IsChannelPage;
            _toolHost.IsVisible = chrome.IsChannelPage;
        });
        _scope.Watch(chrome, nameof(ShellChromeViewModel.ShowPicker), () => _pickerHost.IsVisible = chrome.ShowPicker);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.PickerToggleActive), () =>
            _pickerToggleBtn.Background = chrome.PickerToggleActive ? Ui.P.AccentSoft : Ui.P.Transparent);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.PickerToggleTip), () => ToolTip.SetTip(_pickerToggleBtn, chrome.PickerToggleTip));

        // 顶栏：会话按钮 / 目标摘要 / 主题 / 强调色
        _scope.Watch(chrome, nameof(ShellChromeViewModel.SessionDotOn), () => _sessDot.Background = chrome.SessionDotOn ? Ui.P.OkFg : Ui.P.TagSlateFg);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.SessionName), () => _sessName.Text = chrome.SessionName);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.SessionPills), () =>
        {
            _sessTags.Children.Clear();
            foreach (var pill in chrome.SessionPills)
            {
                _sessTags.Children.Add(ShellUi.Pill(pill.Text, pill.Warn));
            }
        });
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetMain), () =>
        {
            _tbMain.Text = chrome.TargetMain;
            _tbMain.Foreground = chrome.TargetMuted ? Ui.P.Muted : Ui.P.Text;
            _tbMain.FontWeight = chrome.TargetMuted ? FontWeight.Normal : FontWeight.SemiBold;
        });
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetSub), () => _tbSub.Text = chrome.TargetSub);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetMuted), () =>
        {
            _tbMain.Foreground = chrome.TargetMuted ? Ui.P.Muted : Ui.P.Text;
            _tbMain.FontWeight = chrome.TargetMuted ? FontWeight.Normal : FontWeight.SemiBold;
        });
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetActionIcon), ApplyTargetAction);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetActionTip), ApplyTargetAction);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.TargetActionCommand), ApplyTargetAction);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.ThemeIcon), () => _themeBtn.Child = Ui.Icon(chrome.ThemeIcon, 15, Ui.P.Text));
        _scope.Watch(chrome, nameof(ShellChromeViewModel.ThemeTip), () => ToolTip.SetTip(_themeBtn, chrome.ThemeTip));
        _scope.Watch(chrome, nameof(ShellChromeViewModel.AccentDots), RebuildAccentDots);

        // 状态栏
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusDotOn), () => _statusDot.Background = chrome.StatusDotOn ? Ui.P.OkFg : Ui.P.TagSlateFg);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusCapture), () => _statusCapture.Text = chrome.StatusCapture);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusCounts), () => _statusCounts.Text = chrome.StatusCounts);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusDisplay), () => _statusDisplay.Text = chrome.StatusDisplay);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusDisplayVisible), () => _statusDisplay.IsVisible = chrome.StatusDisplayVisible);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusBlocked), () => _statusBlocked.Text = chrome.StatusBlocked);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusBlockedVisible), () => _statusBlocked.IsVisible = chrome.StatusBlockedVisible);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusModified), () => _statusModified.Text = chrome.StatusModified);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusModifiedVisible), () => _statusModified.IsVisible = chrome.StatusModifiedVisible);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusSent), () => _statusSent.Text = chrome.StatusSent);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusSentVisible), () => _statusSent.IsVisible = chrome.StatusSentVisible);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusRight), () => _statusRight.Text = chrome.StatusRight);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.StatusRightTone), () => _statusRight.Foreground = ToneBrush(chrome.StatusRightTone));

        // 功能坞
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockOpen), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockTabs), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockTitle), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockIcon), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockGroupLabel), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockDescription), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockKv), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockFooterLeft), ApplyDock);
        _scope.Watch(chrome, nameof(ShellChromeViewModel.DockFooterRight), ApplyDock);

        // 左侧选择列表（网卡 / 应用）
        _scope.Watch(picker, nameof(ChannelPickerViewModel.Visible), () => _pickerHost.IsVisible = picker.Visible);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.Collapsed), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.Kind), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.Title), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.CountText), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.RailCount), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.RailTip), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.ExpandTip), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.ShowSearch), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.AppFilter), ApplyPickerLayout);
        _scope.Watch(picker, nameof(ChannelPickerViewModel.Rows), () =>
        {
            if (!picker.Collapsed)
            {
                RefreshPickerRows();
            }
        });
        _scope.Watch(picker, nameof(ChannelPickerViewModel.EmptyText), () =>
        {
            if (!picker.Collapsed)
            {
                RefreshPickerRows();
            }
        });
        _scope.Watch(picker, nameof(ChannelPickerViewModel.HasRows), () =>
        {
            if (!picker.Collapsed)
            {
                RefreshPickerRows();
            }
        });

        // 命令面板打开时收起分组菜单
        _scope.Watch(chrome.Palette, nameof(CommandPaletteViewModel.IsOpen), () =>
        {
            if (chrome.Palette.IsOpen)
            {
                chrome.CloseMenuCommand.Execute(null);
            }
        });
    }

    /// <summary>应用界面缩放：整体布局按档位缩放并记忆（0.8–1.5）。</summary>
    /// <param name="zoom">目标缩放值（会归一到最近档位）。</param>
    private void ApplyZoom(double zoom)
    {
        _zoom = UiZoom.Normalize(zoom);
        // ponytail: 只缩放窗口内容；ToolTip / Popup / 独立窗口不套 LayoutTransform，系统 DPI 缩放仍由平台叠加
        _zoomHost.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        UiZoom.Save(_zoom);
    }

    /// <summary>刷新右侧坞宽：未拖拽过时随窗口放大（上限 420），拖拽后固定为用户宽度。</summary>
    private void UpdateDockWidth()
    {
        var windowWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        var preferred = WorkspaceLayoutDefaults.ResponsiveDockWidth(_ui.Panels.DockWidth, windowWidth);
        // 窗口越窄，右侧坞占比越高会把主区挤扁：按窗口宽度 36% 封顶（不低于坞最小宽 200）
        var cap = Math.Max(WorkspaceLayoutDefaults.MinDockWidth, Math.Round(windowWidth * 0.36));
        _dockHost.Width = Math.Min(preferred, cap);
        UpdatePickerWidth();
    }

    /// <summary>左侧选择列表宽度：随窗口宽度收缩（下限 170、上限 228），窄窗口下把空间让给主区。</summary>
    private void UpdatePickerWidth()
    {
        var picker = _chrome.Picker;
        var windowWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        _pickerHost.Width = picker.Collapsed
            ? ShellMetrics.PickerRailWidth
            : Math.Clamp(Math.Round(windowWidth * 0.2), 170, ShellMetrics.PickerWidth);
    }

    /// <summary>启动时恢复上次的包详情：有记忆且上次窗口是打开的，就切到会话管理页并重开该包的详情窗口。</summary>
    private async Task RestoreLastDetailAsync()
    {
        if (UiDetailMemory.Load() is not { Open: true } last)
        {
            return;
        }

        _chrome.Navigate(ShellPage.Sessions);
        await _libraryPage.RestoreAsync(last.SessionId, last.PacketId);
    }

    private void ApplyPage(ShellPage page)
    {
        foreach (var (key, control) in _pageRoots)
        {
            control.IsVisible = key == page;
        }

        _topBar.IsVisible = _chrome.IsChannelPage;
        _toolHost.IsVisible = _chrome.IsChannelPage;
        _dockHost.IsVisible = _chrome.DockOpen;
        UpdateDockWidth();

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

    private void ApplyTargetAction()
    {
        var icon = _chrome.TargetActionIcon;
        if (string.IsNullOrEmpty(icon))
        {
            _tbActionHost.Content = null;
            _tbActionHost.IsVisible = false;
            return;
        }

        var command = _chrome.TargetActionCommand;
        _tbActionHost.Content = ShellUi.IconButton(icon, _chrome.TargetActionTip, () => command?.Execute(null));
        _tbActionHost.IsVisible = true;
    }

    private void RebuildAccentDots()
    {
        var palette = Ui.P;
        _accentRow.Children.Clear();
        foreach (var dot in _chrome.AccentDots)
        {
            var captured = dot;
            var swatch = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                BorderBrush = dot.Selected ? palette.Text : palette.Transparent,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(2),
                Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(Color.Parse(dot.Hex)),
                },
            };
            swatch.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(swatch).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                captured.SelectCommand.Execute(null);
                e.Handled = true;
            };
            ToolTip.SetTip(swatch, dot.Tooltip);
            _accentRow.Children.Add(swatch);
        }
    }

    private void ApplyDock()
    {
        _dockHost.IsVisible = _chrome.DockOpen;
        if (_chrome.DockOpen)
        {
            RebuildDock();
        }
    }

    private void RebuildDock()
    {
        var palette = Ui.P;
        var chrome = _chrome;

        var tabs = Ui.HStack(2);
        tabs.Margin = new Thickness(4, 4, 4, 2);
        foreach (var item in chrome.DockTabs)
        {
            var captured = item;
            var tab = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(4),
                Background = item.IsActive ? palette.AccentSoft : palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = Ui.Icon(item.Icon, 13, item.IsActive ? palette.AccentText : palette.Muted),
            };
            tab.PointerEntered += (_, _) =>
            {
                if (!captured.IsActive)
                {
                    tab.Background = palette.Hover;
                }
            };
            tab.PointerExited += (_, _) => tab.Background = captured.IsActive ? palette.AccentSoft : palette.Transparent;
            tab.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed)
                {
                    captured.SelectCommand.Execute(null);
                    e.Handled = true;
                }
            };
            ToolTip.SetTip(tab, item.Tooltip);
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
        var headIcon = Ui.Icon(chrome.DockIcon, 13, palette.Text);
        var title = Ui.Text(chrome.DockTitle, 12, palette.Text, FontWeight.SemiBold);
        var groupTag = ShellUi.Pill(chrome.DockGroupLabel);
        var close = ShellUi.IconButton("x", "收起功能坞", () => chrome.CloseDockCommand.Execute(null), size: 12);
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
            Text = chrome.DockDescription,
            FontSize = 11,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
        });
        var kv = chrome.DockKv;
        var info = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", Math.Max(1, kv.Count)))),
            RowSpacing = 5,
            ColumnSpacing = 8,
        };
        for (var row = 0; row < kv.Count; row++)
        {
            var keyText = Ui.Text(kv[row].Key, 10.5, palette.Muted);
            var valueText = Ui.Text(kv[row].Value, 10.5, palette.Text, ellipsis: true);
            Grid.SetRow(keyText, row);
            Grid.SetRow(valueText, row);
            Grid.SetColumn(valueText, 1);
            info.Children.Add(keyText);
            info.Children.Add(valueText);
        }

        body.Children.Add(info);
        body.Children.Add(Ui.Clickable(
            Ui.Text("在面板工作台中打开 →", 11, palette.AccentText, FontWeight.SemiBold),
            () => chrome.OpenInWorkbenchCommand.Execute(null),
            bg: palette.AccentSoft,
            radius: 4,
            padding: new Thickness(10, 6, 10, 6)));
        var bodyScroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var footGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 5,
        };
        var footIcon = Ui.Icon("cube", 11, palette.Muted);
        var footLeft = Ui.Text(chrome.DockFooterLeft, 10, palette.Muted, ellipsis: true);
        var footRight = Ui.Text(chrome.DockFooterRight, 10, palette.Muted);
        Grid.SetColumn(footLeft, 1);
        Grid.SetColumn(footRight, 2);
        footGrid.Children.Add(footIcon);
        footGrid.Children.Add(footLeft);
        footGrid.Children.Add(footRight);
        var foot = new Border
        {
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            Child = footGrid,
        };

        _dockHost.Child = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { tabsScroll, head, bodyScroll, foot },
        };
        Grid.SetRow(head, 1);
        Grid.SetRow(bodyScroll, 2);
        Grid.SetRow(foot, 3);
    }

    private void ApplyPickerLayout()
    {
        var picker = _chrome.Picker;
        UpdatePickerWidth();
        _pickerHost.Child = picker.Collapsed ? _pickerRail : _pickerGrid;
        _pickerTitle.Text = picker.Title;
        _pickerCount.Text = picker.CountText;
        _pickerPickAppsBtn.IsVisible = picker.Kind == "app";
        _pickerSearchField.IsVisible = picker.ShowSearch;
        _pickerRailCount.Text = picker.RailCount;
        ToolTip.SetTip(_pickerRailCount, picker.RailTip);
        ToolTip.SetTip(_pickerExpandBtn, picker.ExpandTip);
        if (picker.Collapsed)
        {
            return;
        }

        if (!string.Equals(_pickerSearch.Text ?? string.Empty, picker.AppFilter, StringComparison.Ordinal))
        {
            _pickerSyncing = true;
            try
            {
                _pickerSearch.Text = picker.AppFilter;
            }
            finally
            {
                _pickerSyncing = false;
            }
        }

        RefreshPickerRows();
    }

    /// <summary>按视图模型行投影刷新左侧列表（保留搜索框与焦点，仅重建行）。</summary>
    private void RefreshPickerRows()
    {
        var palette = Ui.P;
        var picker = _chrome.Picker;
        _pickerList.Children.Clear();
        if (!picker.HasRows)
        {
            _pickerList.Children.Add(PickerEmpty(picker.EmptyText));
            return;
        }

        foreach (var row in picker.Rows)
        {
            var captured = row;
            Control body;
            if (row.Meta is not null)
            {
                var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
                var nameText = Ui.Text(row.Name, 11.5, row.Selected ? palette.AccentText : palette.Text, row.Selected ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true);
                var metaText = Ui.Text(row.Meta, 9.5, palette.Muted, mono: true);
                metaText.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(nameText, 0);
                Grid.SetColumn(metaText, 1);
                top.Children.Add(nameText);
                top.Children.Add(metaText);
                var stack = new StackPanel { Spacing = 1 };
                stack.Children.Add(top);
                if (!string.IsNullOrWhiteSpace(row.SubText))
                {
                    stack.Children.Add(Ui.Text(row.SubText, 9.5, palette.Muted, ellipsis: true));
                }

                body = stack;
            }
            else
            {
                var nameRow = Ui.HStack(4);
                nameRow.Children.Add(Ui.Icon(row.Icon, 11, row.IconOn ? palette.OkFg : palette.Muted));
                nameRow.Children.Add(Ui.Text(row.Name, 11.5, row.Selected ? palette.AccentText : palette.Text, row.Selected ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true));
                var stack = new StackPanel { Spacing = 1 };
                stack.Children.Add(nameRow);
                stack.Children.Add(Ui.Text(row.SubText, 10, palette.Muted, ellipsis: true));
                body = stack;
            }

            Control? trailing = null;
            if (row.Tag is { Length: > 0 } tag)
            {
                trailing = PickerTag(tag, row.TagWarn);
            }

            var item = PickerRow(row.Selected, () => row.Command.Execute(null), body, trailing);
            ToolTip.SetTip(item, row.Tooltip);
            _pickerList.Children.Add(item);
        }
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

    private static IBrush ToneBrush(string tone) => tone switch
    {
        "accent" => Ui.P.AccentText,
        "bad" => Ui.P.BadFg,
        "inf" => Ui.P.InfFg,
        "ok" => Ui.P.OkFg,
        _ => Ui.P.Muted,
    };

    // ───────────────────────── 控件树装配（纯视图） ─────────────────────────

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

        // Toast 浮条：右下角、不拦截点击，4 秒后自动移除（历史仍由通知中心承载）
        Grid.SetRowSpan(_toastHost, 2);
        root.Children.Add(_toastHost);
        return root;
    }

    /// <summary>Toast：通知以右下角浮条短暂出现（最多同屏 3 条、4 秒后移除），不取代通知历史。</summary>
    private void OnNotified(object? sender, UiNotification notification)
    {
        var palette = Ui.P;
        var (bg, fg) = notification.Level switch
        {
            UiNotificationLevel.Error => (palette.BadBg, palette.BadFg),
            UiNotificationLevel.Warning => (palette.TagAmberBg, palette.TagAmberFg),
            UiNotificationLevel.Success => (palette.OkBg, palette.OkFg),
            _ => (palette.SurfaceAlt, palette.Text),
        };
        var text = Ui.Text($"{notification.Code} · {notification.Message}", 10.5, fg, ellipsis: true);
        text.MaxWidth = 420;
        var card = new Border
        {
            Background = bg,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 7, 12, 7),
            Child = text,
        };

        _toastHost.Children.Add(card);
        while (_toastHost.Children.Count > 3)
        {
            _toastHost.Children.RemoveAt(0);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _toastHost.Children.Remove(card);
        };
        timer.Start();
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

        var bottom = new StackPanel { Spacing = 2 };
        bottom.Margin = new Thickness(0, 0, 0, 6);
        var separatorAdded = false;
        foreach (var item in _chrome.RailItems)
        {
            if (item.Page is ShellPage.Sessions or ShellPage.Config)
            {
                bottom.Children.Add(BuildRailItem(item));
                continue;
            }

            if (!separatorAdded && item.Page == ShellPage.Diag)
            {
                top.Children.Add(new Border { Height = 1, Width = 32, Background = palette.Divider, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) });
                separatorAdded = true;
            }

            top.Children.Add(BuildRailItem(item));
        }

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

    private Border BuildRailItem(ShellChromeViewModel.RailItem item)
    {
        var palette = Ui.P;
        var iconHost = new Grid { Width = 26, Height = 20 };
        var iconControl = Ui.Icon(item.Icon, 18, palette.Text);
        iconControl.HorizontalAlignment = HorizontalAlignment.Center;
        iconControl.VerticalAlignment = VerticalAlignment.Center;
        iconHost.Children.Add(iconControl);

        Border? live = null;
        if (item.IsLive)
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
            var capturedLive = live;
            _scope.Watch(item, nameof(ShellChromeViewModel.RailItem.LiveOn), () =>
                capturedLive.Background = item.LiveOn ? palette.OkFg : palette.TagSlateFg);
        }

        if (item.HasBadge)
        {
            var badgeBlock = new TextBlock
            {
                Text = item.BadgeText,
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
                IsVisible = item.BadgeVisible,
            };
            iconHost.Children.Add(badgeHost);
            _scope.Watch(item, nameof(ShellChromeViewModel.RailItem.BadgeText), () => badgeBlock.Text = item.BadgeText);
            _scope.Watch(item, nameof(ShellChromeViewModel.RailItem.BadgeVisible), () => badgeHost.IsVisible = item.BadgeVisible);
        }

        var labelBlock = Ui.Text(item.Label, 10, palette.Muted, ellipsis: true);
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
            if (!item.IsSelected)
            {
                root.Background = palette.Hover;
            }
        };
        root.PointerExited += (_, _) =>
        {
            if (!item.IsSelected)
            {
                root.Background = palette.Transparent;
            }
        };
        root.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
            {
                item.SelectCommand.Execute(null);
                e.Handled = true;
            }
        };
        ToolTip.SetTip(root, item.Tooltip);
        _scope.Watch(item, nameof(ShellChromeViewModel.RailItem.IsSelected), () =>
        {
            var on = item.IsSelected;
            root.Background = on ? palette.Selected : palette.Transparent;
            labelBlock.Foreground = on ? palette.Text : palette.Muted;
            labelBlock.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            indicator.IsVisible = on;
        });
        return root;
    }

    // ───────────────────────── 42px 合并顶栏 ─────────────────────────

    private Border BuildTopBar()
    {
        var palette = Ui.P;
        _sessDot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg };
        _sessName = Ui.Text("未开始会话", 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        _sessName.MaxWidth = 170;
        _sessTags = Ui.HStack(4);
        var sessContent = Ui.HStack(6);
        sessContent.VerticalAlignment = VerticalAlignment.Center;
        sessContent.Children.Add(_sessDot);
        sessContent.Children.Add(_sessName);
        sessContent.Children.Add(_sessTags);
        _sessButton = new Border
        {
            Height = 28,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            Background = palette.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = sessContent,
        };
        _sessButton.PointerEntered += (_, _) => _sessButton.Background = palette.Hover;
        _sessButton.PointerExited += (_, _) => _sessButton.Background = palette.Transparent;
        _sessButton.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_sessButton).Properties.IsLeftButtonPressed)
            {
                _chrome.SessionClickCommand.Execute(null);
                e.Handled = true;
            }
        };
        ToolTip.SetTip(_sessButton, "会话管理：切换 / 新建 / 保存 / 导出");

        _tbMain = Ui.Text(string.Empty, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        _tbSub = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        var target = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        target.Children.Add(_tbMain);
        target.Children.Add(_tbSub);

        _tbActionHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };

        var search = ShellUi.IconButton("search", "命令面板 Ctrl+K", () => _chrome.OpenPaletteCommand.Execute(null));
        _pickerToggleBtn = ShellUi.IconButton("panel", _chrome.PickerToggleTip, () => _chrome.TogglePickerCommand.Execute(null));
        var config = ShellUi.IconButton("gear", "配置中心 F4", () => _chrome.OpenConfigCommand.Execute(null));
        _themeBtn = ShellUi.IconButton(_chrome.ThemeIcon, _chrome.ThemeTip, () => _chrome.CycleThemeCommand.Execute(null));

        _accentRow = Ui.HStack(2);
        _accentRow.VerticalAlignment = VerticalAlignment.Center;
        _accentRow.Margin = new Thickness(4, 0, 0, 0);
        RebuildAccentDots();

        var right = Ui.HStack(2);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(_tbActionHost);
        right.Children.Add(search);
        right.Children.Add(_pickerToggleBtn);
        right.Children.Add(config);
        right.Children.Add(_themeBtn);
        right.Children.Add(_accentRow);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(10, 0, 10, 0),
        };
        Grid.SetColumn(_sessButton, 0);
        var sep = ShellUi.VSep(18, 0);
        Grid.SetColumn(sep, 1);
        Grid.SetColumn(target, 2);
        Grid.SetColumn(right, 3);
        grid.Children.Add(_sessButton);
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

    // ───────────────────────── 38px 单行工具栏 ─────────────────────────

    private Grid BuildToolbars()
    {
        var host = new Grid();
        foreach (var bar in _chrome.Toolbars)
        {
            var control = BuildToolbar(bar);
            _scope.Watch(bar, nameof(ShellChromeViewModel.ToolbarState.IsVisible), () => control.IsVisible = bar.IsVisible);
            host.Children.Add(control);
        }

        return host;
    }

    private Border BuildToolbar(ShellChromeViewModel.ToolbarState bar)
    {
        var palette = Ui.P;
        // 窄窗口下工具按钮自动换行（工具栏高度随内容增长），不再把右侧工具裁掉
        var left = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Margin = new Thickness(8, 2, 8, 2);

        foreach (var tool in bar.Tools)
        {
            if (tool.SeparatorBefore)
            {
                var separator = ShellUi.VSep(16, 4);
                separator.Margin = new Thickness(0, 0, 4, 0);
                left.Children.Add(separator);
            }

            var captured = tool;
            var button = new ShellToolButton(tool.Label, tool.Icon, () => captured.Command.Execute(null), primary: tool.IsPrimary, on: tool.IsOn);
            button.Root.Margin = new Thickness(0, 0, 4, 0);
            ToolTip.SetTip(button.Root, tool.Tooltip);
            left.Children.Add(button.Root);
            _scope.Watch(tool, nameof(ShellChromeViewModel.ToolButtonState.IsEnabled), () => button.SetEnabled(tool.IsEnabled));
            _scope.Watch(tool, nameof(ShellChromeViewModel.ToolButtonState.IsOn), () => button.SetOn(tool.IsOn));
        }

        var right = Ui.HStack(2);
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(0, 0, 8, 0);
        foreach (var menu in bar.Menus)
        {
            var groupKey = menu.Group.ToString();
            var capturedMenu = menu;
            var menuButton = new ShellToolButton(menu.Label, "chevron", () => capturedMenu.ToggleCommand.Execute(null), on: menu.IsOpen);
            menuButton.Root.Padding = new Thickness(8, 0, 6, 0);
            ToolTip.SetTip(menuButton.Root, menu.Tooltip);
            right.Children.Add(menuButton.Root);
            _menuAnchors[(bar.Mode, groupKey)] = menuButton.Root;
            _scope.Watch(menu, nameof(ShellChromeViewModel.GroupMenuState.IsOpen), () =>
            {
                menuButton.SetOn(menu.IsOpen);
                SyncMenu(menu, groupKey);
            });
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        return new Border
        {
            MinHeight = ShellMetrics.ToolbarHeight,
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
            IsVisible = bar.IsVisible,
        };
    }

    private void SyncMenu(ShellChromeViewModel.GroupMenuState state, string groupKey)
    {
        if (state.IsOpen)
        {
            if (string.Equals(_menuPopupGroup, groupKey, StringComparison.Ordinal))
            {
                return;
            }

            OpenMenuPopup(state, groupKey);
            return;
        }

        if (string.Equals(_menuPopupGroup, groupKey, StringComparison.Ordinal))
        {
            CloseMenuPopup();
        }
    }

    private void OpenMenuPopup(ShellChromeViewModel.GroupMenuState state, string groupKey)
    {
        CloseMenuPopup();
        var mode = _chrome.Toolbars.FirstOrDefault(bar => bar.IsVisible)?.Mode ?? "nic";
        if (!_menuAnchors.TryGetValue((mode, groupKey), out var anchor))
        {
            return;
        }

        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 1, Margin = new Thickness(4) };
        foreach (var item in state.Items)
        {
            var captured = item;
            var row = Ui.HStack(8);
            row.Children.Add(Ui.Icon(item.Icon, 12, palette.Text));
            row.Children.Add(Ui.Text(item.Title, 11.5, palette.Text, ellipsis: true));
            var entry = Ui.Clickable(row, () => captured.Command.Execute(null), radius: 4, padding: new Thickness(8, 6, 12, 6));
            if (item.IsActive)
            {
                entry.Background = palette.AccentSoft;
                entry.PointerExited += (_, _) => entry.Background = palette.AccentSoft;
            }

            stack.Children.Add(entry);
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
            if (ReferenceEquals(_menuPopup, popup))
            {
                _menuPopup = null;
                _menuPopupGroup = null;
                _chrome.CloseMenuCommand.Execute(null);
            }
        };
        _menuPopup = popup;
        _menuPopupGroup = groupKey;
        popup.Open();
    }

    private void CloseMenuPopup()
    {
        if (_menuPopup is { } popup)
        {
            _menuPopup = null;
            _menuPopupGroup = null;
            popup.Close();
        }
    }

    // ───────────────────────── 28px 状态栏 ─────────────────────────

    private Border BuildStatusBar()
    {
        var palette = Ui.P;
        _statusDot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = palette.TagSlateFg, VerticalAlignment = VerticalAlignment.Center };
        _statusCapture = Ui.Text("已停止", 10.5, palette.Muted);
        _statusCounts = Ui.Text("数据包总数：0 个", 10.5, palette.Muted);
        _statusDisplay = Ui.Text("显示 0", 10.5, palette.Muted);
        _statusBlocked = Ui.Text("已拦截 0", 10.5, palette.Muted);
        _statusModified = Ui.Text("已修改 0", 10.5, palette.Muted);
        _statusSent = Ui.Text("已发送 0", 10.5, palette.Muted);
        _statusRight = Ui.Text("NetLens 桌面 · 本地处理", 10, palette.Muted, ellipsis: true);
        _statusRight.MaxWidth = 260;

        var left = Ui.HStack(12);
        left.VerticalAlignment = VerticalAlignment.Center;
        left.Margin = new Thickness(10, 0, 0, 0);
        left.Children.Add(_statusDot);
        left.Children.Add(_statusCapture);
        left.Children.Add(_statusCounts);
        left.Children.Add(_statusDisplay);
        left.Children.Add(_statusBlocked);
        left.Children.Add(_statusModified);
        left.Children.Add(_statusSent);
        left.Children.Add(_statusRight);

        var services = Ui.HStack(4);
        services.VerticalAlignment = VerticalAlignment.Center;
        services.Margin = new Thickness(0, 0, 10, 0);
        foreach (var toggle in _chrome.ServiceToggles)
        {
            services.Children.Add(BuildServiceToggle(toggle));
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

    private Border BuildServiceToggle(ShellChromeViewModel.ServiceToggleState toggle)
    {
        var palette = Ui.P;
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        var text = Ui.Text(toggle.Label, 10, palette.Muted);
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
                toggle.ToggleCommand.Execute(null);
                e.Handled = true;
            }
        };
        ToolTip.SetTip(button, toggle.Tooltip);
        _scope.Watch(toggle, nameof(ShellChromeViewModel.ServiceToggleState.IsOn), () =>
        {
            dot.Background = toggle.IsOn ? palette.OkFg : palette.TagSlateFg;
            text.Foreground = toggle.IsOn ? palette.AccentText : palette.Muted;
        });
        return button;
    }

    // ───────────────────────── 左侧选择列表（网卡 / 应用） ─────────────────────────

    private void BuildPicker()
    {
        var palette = Ui.P;
        var picker = _chrome.Picker;

        _pickerTitle = Ui.Text(picker.Title, 11.5, palette.Text, FontWeight.SemiBold);
        _pickerCount = Ui.Text(picker.CountText, 10, palette.Muted);
        _pickerPickAppsBtn = ShellUi.IconButton("plus", "获取系统进程：选择更多程序", () => picker.PickAppsCommand.Execute(null), size: 13);
        _pickerPickAppsBtn.Width = 24;
        _pickerPickAppsBtn.Height = 24;
        var refresh = ShellUi.IconButton("refresh", "刷新列表", () => picker.RefreshCommand.Execute(null), size: 13);
        refresh.Width = 24;
        refresh.Height = 24;
        var hide = ShellUi.IconButton("panel", "隐藏列表（收起左侧栏）", () => picker.ToggleCollapsedCommand.Execute(null), size: 13);
        hide.Width = 24;
        hide.Height = 24;
        var acts = Ui.HStack(1);
        acts.Children.Add(_pickerPickAppsBtn);
        acts.Children.Add(refresh);
        acts.Children.Add(hide);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 5, Height = 36, Margin = new Thickness(8, 0, 4, 0) };
        Grid.SetColumn(_pickerTitle, 0);
        Grid.SetColumn(_pickerCount, 1);
        Grid.SetColumn(acts, 3);
        header.Children.Add(_pickerTitle);
        header.Children.Add(_pickerCount);
        header.Children.Add(acts);

        _pickerSearch = new TextBox
        {
            Text = picker.AppFilter,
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
        _pickerSearch.TextChanged += (_, _) =>
        {
            if (_pickerSyncing)
            {
                return;
            }

            _chrome.Picker.AppFilter = _pickerSearch.Text ?? string.Empty;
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
        Grid.SetColumn(_pickerSearch, 1);
        searchRow.Children.Add(searchIcon);
        searchRow.Children.Add(_pickerSearch);
        _pickerSearchField = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ShellMetrics.CtrlRadius),
            Margin = new Thickness(8, 4, 8, 4),
            Child = searchRow,
            IsVisible = picker.ShowSearch,
        };

        _pickerList = new StackPanel { Spacing = 2, Margin = new Thickness(6, 0, 6, 6) };
        var scroll = new ScrollViewer
        {
            Content = _pickerList,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        _pickerGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 2,
        };
        Grid.SetRow(header, 0);
        Grid.SetRow(_pickerSearchField, 1);
        Grid.SetRow(scroll, 2);
        _pickerGrid.Children.Add(header);
        _pickerGrid.Children.Add(_pickerSearchField);
        _pickerGrid.Children.Add(scroll);

        _pickerExpandBtn = ShellUi.IconButton("panel", picker.ExpandTip, () => picker.ToggleCollapsedCommand.Execute(null), size: 15);
        _pickerRailCount = Ui.Text(picker.RailCount, 10, palette.Muted, mono: true);
        _pickerRail = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        _pickerRail.Children.Add(_pickerExpandBtn);
        _pickerRail.Children.Add(_pickerRailCount);
    }

    // ───────────────────────── 快捷键与键盘 ─────────────────────────

    /// <summary>
    /// 注册快捷键（§30.3 IShortcutService）：全局命令按 Id 登记，按键在每次按键时按 <see cref="UiShortcutMap"/>
    /// 当前映射解析（改键即时生效）；页内局部手势仍按固定组合登记。
    /// </summary>
    private void RegisterShortcuts()
    {
        AddShortcut("sessions.import", () => _chrome.Navigate(ShellPage.Sessions));
        AddShortcut("sessions.export", () => _chrome.ExportCommand.Execute(null));
        AddShortcut("page.refresh", () => _chrome.RefreshCommand.Execute(null));
        AddShortcut("flow.follow", _chrome.OpenFollowFromCurrent);
        AddShortcut("command.palette", () => _chrome.TogglePaletteCommand.Execute(null));
        // 缩放只登记主键盘 = / -（小键盘 +/- 留给数字输入场景）
        AddShortcut("zoom.in", () => ApplyZoom(UiZoom.Next(_zoom)));
        AddShortcut("zoom.out", () => ApplyZoom(UiZoom.Prev(_zoom)));
        AddShortcut("zoom.reset", () => ApplyZoom(1.0));
        RefreshShortcutRegistry();
    }

    /// <summary>按当前映射重建注册表并检查冲突（改键后调用，避免旧手势残留导致假冲突）。</summary>
    internal void RefreshShortcutRegistry()
    {
        _ui.Shortcuts.Reset();
        foreach (var entry in _shortcuts)
        {
            _ui.Shortcuts.Register(new UiShortcutBinding(entry.Gesture, entry.Command));
        }

        // 冲突在启动与改键后暴露，避免重复手势静默失效（§30.3 IShortcutService.Validate）。
        var conflicts = _ui.Shortcuts.Validate();
        if (conflicts.Count > 0)
        {
            _ui.Notifications.Show(
                UiNotificationLevel.Warning,
                LogEvents.UiInteractionDegraded,
                "快捷键冲突：" + string.Join("；", conflicts.Select(item => $"{item.Gesture} → {string.Join('/', item.Commands)}")));
        }
    }

    /// <summary>登记一条可改键的全局命令（按键取 <see cref="UiShortcutMap"/> 当前映射）。</summary>
    /// <param name="id">命令标识（<see cref="UiShortcutMap.Defaults"/> 中的 Id）。</param>
    /// <param name="invoke">行为；返回 <c>false</c> 表示不适用，交给后续处理器。</param>
    private void AddShortcut(string id, Action invoke) =>
        AddShortcut(id, () => { invoke(); return true; });

    private void AddShortcut(string id, Func<bool> invoke)
    {
        var definition = UiShortcutMap.Defaults.First(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        _shortcuts.Add(new ShortcutEntry(definition.Id, string.Empty, definition.Label, invoke));
    }

    /// <summary>
    /// 登记页内局部手势（详情坞等，不参与改键）；返回 <c>false</c> 表示该处理器当前不适用（如所在页未显示），
    /// 由后续处理器接手。同一手势多页各登记一次不会报冲突。
    /// </summary>
    internal void AddShortcut(Key key, KeyModifiers modifiers, string gesture, string command, Func<bool> invoke)
    {
        _shortcuts.Add(new ShortcutEntry(null, gesture, command, invoke, key, modifiers));
        _ui.Shortcuts.Register(new UiShortcutBinding(gesture, command));
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_palette.HandleKey(e))
        {
            return;
        }

        if (e.Key == Key.Escape && _menuPopup is not null)
        {
            _chrome.CloseMenuCommand.Execute(null);
            e.Handled = true;
            return;
        }

        foreach (var entry in _shortcuts)
        {
            var (key, modifiers) = entry.Keys();
            if (e.Key == key && e.KeyModifiers == modifiers && entry.Invoke())
            {
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    /// <summary>一条快捷键登记：全局命令按 Id 取当前映射，局部手势固定组合。</summary>
    /// <param name="Id">全局命令标识（局部手势为 <c>null</c>）。</param>
    /// <param name="Text">局部手势文本（全局为空，手势由映射生成）。</param>
    /// <param name="Command">展示名。</param>
    /// <param name="Invoke">行为。</param>
    /// <param name="Key">局部手势按键（全局由映射解析）。</param>
    /// <param name="Modifiers">局部手势修饰键（全局由映射解析）。</param>
    private sealed record ShortcutEntry(
        string? Id,
        string Text,
        string Command,
        Func<bool> Invoke,
        Key Key = Key.None,
        KeyModifiers Modifiers = KeyModifiers.None)
    {
        /// <summary>登记到注册表的手势文本（全局命令随改键变化）。</summary>
        public string Gesture => Id is null ? Text : UiShortcutMap.GestureOf(Id);

        /// <summary>当前生效的按键：全局命令读改键映射，局部手势用固定组合。</summary>
        public (Key Key, KeyModifiers Modifiers) Keys()
        {
            if (Id is null)
            {
                return (Key, Modifiers);
            }

            var definition = UiShortcutMap.Defaults.First(item => string.Equals(item.Id, Id, StringComparison.Ordinal));
            return UiShortcutMap.Resolve(definition);
        }
    }

    private void OnRecreateRequested(object? sender, EventArgs e) => Recreate();
}
