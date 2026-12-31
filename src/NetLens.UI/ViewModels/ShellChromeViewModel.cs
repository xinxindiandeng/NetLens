namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Workspaces;
using NetLens.UI.Services;

/// <summary>
/// 主窗口外壳视图模型（原型桌面外壳 §26.2 / §29.10 / §29.15）：
/// 图标轨导航、合并顶栏（会话按钮 / 目标摘要 / 通道入口 / 主题三态 / 强调色预设）、单行工具栏（三通道动作 + 七组面板二级菜单）、
/// 状态栏（计数 + 服务开关 + 通知 / 忙碌位）、左侧选择列表状态、右侧功能坞（22 面板页签与详情）与命令面板命令目录。
/// 视图 <see cref="MainWindow"/> 只做绑定：把属性写到控件、把点击转发给这里的命令；不再持有任何业务判断。
/// </summary>
internal sealed class ShellChromeViewModel : ObservableObject, IDisposable
{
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

    private readonly ShellViewModel _shell;
    private readonly UiServices _ui;
    private readonly ShellCommandService _commands;
    private readonly IUiDispatcher _dispatcher;
    private readonly ChannelPickerViewModel _picker;
    private readonly CommandPaletteViewModel _palette;
    private readonly CaptureWorkbenchViewModel _nic;
    private readonly TxnWorkbenchViewModel _app;
    private readonly TxnWorkbenchViewModel _web;
    private readonly Dictionary<string, bool> _svcState = new(StringComparer.Ordinal) { ["api"] = false, ["webhook"] = false, ["mcp"] = false };
    private readonly List<IDisposable> _subscriptions = [];
    private string _dockPanelId = "detail";
    private bool _dockOpen;
    private string? _openMenuGroup;
    private string? _noticeText;
    private string _noticeTone = "muted";
    private CancellationTokenSource? _noticeCts;
    private bool _updating;
    private bool _disposed;
    private bool _sessionDotOn;
    private string _sessionName = "未开始会话";
    private IReadOnlyList<PillState> _sessionPills = [];
    private string _targetMain = string.Empty;
    private string _targetSub = string.Empty;
    private bool _targetMuted;
    private string? _targetActionIcon;
    private string _targetActionTip = string.Empty;
    private ICommand? _targetActionCommand;
    private string _themeIcon = "monitor";
    private string _themeTip = string.Empty;
    private IReadOnlyList<AccentDot> _accentDots = [];
    private bool _statusDotOn;
    private string _statusCapture = "已停止";
    private string _statusCounts = "数据包总数：0 个";
    private string _statusDisplay = "显示 0";
    private bool _statusDisplayVisible = true;
    private string _statusBlocked = "已拦截 0";
    private bool _statusBlockedVisible;
    private string _statusModified = "已修改 0";
    private bool _statusModifiedVisible;
    private string _statusSent = "已发送 0";
    private bool _statusSentVisible;
    private string _statusRight = "NetLens 桌面 · 本地处理";
    private string _statusRightTone = "muted";
    private string _dockTitle = string.Empty;
    private string _dockIcon = "cube";
    private string _dockGroupLabel = string.Empty;
    private string _dockDescription = string.Empty;
    private IReadOnlyList<KvRow> _dockKv = [];
    private IReadOnlyList<DockTabItem> _dockTabs = [];
    private string _dockFooterLeft = string.Empty;
    private string _dockFooterRight = "采集已停止";
    private bool _pickerToggleActive;
    private string _pickerToggleTip = "隐藏左侧列表，让抓包区更宽";

    /// <summary>构造外壳视图模型并完成首次装配。</summary>
    /// <param name="shell">外壳视图模型（页面与各子视图模型）。</param>
    /// <param name="ui">界面服务聚合（§30.3）。</param>
    /// <param name="commands">外壳命令服务（导出 / 清空 / 选进程 / 主题 / 窗口）。</param>
    /// <param name="nic">网卡通道工作台视图模型。</param>
    /// <param name="app">应用通道工作台视图模型。</param>
    /// <param name="web">Web 通道工作台视图模型。</param>
    /// <param name="recentStore">命令面板最近使用记录存储。</param>
    public ShellChromeViewModel(
        ShellViewModel shell,
        UiServices ui,
        ShellCommandService commands,
        CaptureWorkbenchViewModel nic,
        TxnWorkbenchViewModel app,
        TxnWorkbenchViewModel web,
        ICommandRecentStore recentStore)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(nic);
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(web);
        ArgumentNullException.ThrowIfNull(recentStore);
        _shell = shell;
        _ui = ui;
        _commands = commands;
        _nic = nic;
        _app = app;
        _web = web;
        _dispatcher = ui.Dispatcher;

        RailItems = BuildRailItems();
        ServiceToggles = BuildServiceToggles();
        _picker = new ChannelPickerViewModel(shell, commands, _dispatcher);
        RebuildAccentDots();
        RefreshThemeState();

        OpenPaletteCommand = new RelayCommand(OpenPalette);
        TogglePaletteCommand = new RelayCommand(TogglePalette);
        SessionClickCommand = new RelayCommand(() => Navigate(ShellPage.Sessions));
        TogglePickerCommand = new RelayCommand(TogglePicker);
        OpenConfigCommand = new RelayCommand(() => Navigate(ShellPage.Config));
        CycleThemeCommand = new AsyncCommand(() => _commands.RunSafeAsync(_commands.CycleThemeAsync));
        ToggleDockCommand = new RelayCommand(ToggleDock);
        CloseDockCommand = new RelayCommand(() => SetDock(false));
        OpenInWorkbenchCommand = new RelayCommand(() => _commands.OpenPanelInWorkbench(_dockPanelId));
        CloseMenuCommand = new RelayCommand(CloseMenu);
        RefreshCommand = new AsyncCommand(() => _commands.RunSafeAsync(_commands.RefreshCurrentAsync));
        ExportCommand = new AsyncCommand(() => _commands.RunSafeAsync(_commands.ExportCurrentAsync));
        ClearCommand = new AsyncCommand(() => _commands.RunSafeAsync(_commands.ClearPacketsAsync));
        PickStartupAppsCommand = new AsyncCommand(() => _commands.RunSafeAsync(_commands.PickStartupAppsAsync));
        // 工具栏按钮直接捕获这些命令实例：必须在命令赋值之后再装配工具栏（否则「保存 / 清空 / 获取进程」点击空引用）。
        (Toolbars, GroupMenus) = BuildToolbars();
        _palette = new CommandPaletteViewModel(BuildPaletteItems(), recentStore);

        _subscriptions.Add(Watch(_shell, OnShellChanged));
        _subscriptions.Add(Watch(_shell.Capture, OnCaptureChanged));
        _subscriptions.Add(Watch(_shell.Library, OnLibraryChanged));
        _subscriptions.Add(Watch(_picker, OnPickerChanged));
        _subscriptions.Add(Watch(_nic, OnWorkbenchChanged));
        _subscriptions.Add(Watch(_app, OnWorkbenchChanged));
        _subscriptions.Add(Watch(_web, OnWorkbenchChanged));
        _shell.Library.SessionItems.CollectionChanged += OnSessionsChanged;
        _subscriptions.Add(new Unsubscriber(() => _shell.Library.SessionItems.CollectionChanged -= OnSessionsChanged));
        _shell.TargetsBar.PropertyChanged += OnTargetsBarChanged;
        _subscriptions.Add(new Unsubscriber(() => _shell.TargetsBar.PropertyChanged -= OnTargetsBarChanged));
        _shell.TargetsBar.AttachPicker(ct => _commands.PickAppsAsync(ct));
        _shell.TargetsBar.AttachDiagnosticsOpener(() => _commands.OpenAttributionDiagnostics());
        if (_shell.AttributionDiagnostics is { } diagnostics)
        {
            diagnostics.AttachExportPathPicker(_ => _commands.PickDiagnosticsPathAsync());
            diagnostics.AttachComponentGuide(text => _ = _ui.Dialogs.AlertAsync("归属组件指南", text));
        }

        _commands.AppearanceChanged += OnAppearanceChanged;
        _ui.Notifications.Notified += OnNotified;
        _ui.Busy.Changed += OnBusyChanged;
        _subscriptions.Add(new Unsubscriber(() =>
        {
            _commands.AppearanceChanged -= OnAppearanceChanged;
            _ui.Notifications.Notified -= OnNotified;
            _ui.Busy.Changed -= OnBusyChanged;
        }));

        ApplyPage();
        UpdateStatusRight();
    }

    /// <summary>外观或强调色已切换（视图收到后重建主窗口以刷新手写控件；视图模型状态保留）。</summary>
    public event EventHandler? RecreateRequested;

    /// <summary>外壳视图模型（页面与各子视图模型）。</summary>
    public ShellViewModel Shell => _shell;

    /// <summary>外壳命令服务（视图保留的兼容入口经此转发异常兜底 / 剪贴板 / 导出 / 窗口动作）。</summary>
    public ShellCommandService Commands => _commands;

    /// <summary>网卡通道工作台视图模型。</summary>
    public CaptureWorkbenchViewModel Nic => _nic;

    /// <summary>应用通道工作台视图模型。</summary>
    public TxnWorkbenchViewModel App => _app;

    /// <summary>Web 通道工作台视图模型。</summary>
    public TxnWorkbenchViewModel Web => _web;

    /// <summary>左侧选择列表视图模型。</summary>
    public ChannelPickerViewModel Picker => _picker;

    /// <summary>命令面板视图模型。</summary>
    public CommandPaletteViewModel Palette => _palette;

    /// <summary>图标轨条目（抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信小程序 / 会话 / 配置）。</summary>
    public IReadOnlyList<RailItem> RailItems { get; }

    /// <summary>三套通道工具栏（nic / app / web）。</summary>
    public IReadOnlyList<ToolbarState> Toolbars { get; }

    /// <summary>工具栏右侧七组面板二级菜单。</summary>
    public IReadOnlyList<GroupMenuState> GroupMenus { get; }

    /// <summary>状态栏右侧服务开关（代理 / API / WebHook / MCP）。</summary>
    public IReadOnlyList<ServiceToggleState> ServiceToggles { get; }

    /// <summary>当前页。</summary>
    public ShellPage Page => _shell.Page;

    /// <summary>当前页是否抓包通道页。</summary>
    public bool IsChannelPage => _shell.IsChannelPage;

    /// <summary>左侧选择列表是否显示（网卡 / 应用页）。</summary>
    public bool ShowPicker => _picker.Visible;

    /// <summary>顶栏「列表显隐」按钮激活态。</summary>
    public bool PickerToggleActive => _pickerToggleActive;

    /// <summary>顶栏「列表显隐」按钮悬停提示。</summary>
    public string PickerToggleTip => _pickerToggleTip;

    /// <summary>右侧功能坞是否展开（仅通道页有效）。</summary>
    public bool DockOpen => _dockOpen && _shell.IsChannelPage;

    /// <summary>右侧功能坞当前面板 id。</summary>
    public string DockPanelId => _dockPanelId;

    /// <summary>功能坞当前面板标题。</summary>
    public string DockTitle => _dockTitle;

    /// <summary>功能坞当前面板图标名。</summary>
    public string DockIcon => _dockIcon;

    /// <summary>功能坞当前面板分组标签。</summary>
    public string DockGroupLabel => _dockGroupLabel;

    /// <summary>功能坞当前面板说明。</summary>
    public string DockDescription => _dockDescription;

    /// <summary>功能坞当前面板键值行（分组 / 标识 / 模块 / 能力）。</summary>
    public IReadOnlyList<KvRow> DockKv => _dockKv;

    /// <summary>功能坞顶部 22 面板图标页签。</summary>
    public IReadOnlyList<DockTabItem> DockTabs => _dockTabs;

    /// <summary>功能坞页脚左侧（「i / N · 通道通道」）。</summary>
    public string DockFooterLeft => _dockFooterLeft;

    /// <summary>功能坞页脚右侧（采集运行中 / 采集已停止）。</summary>
    public string DockFooterRight => _dockFooterRight;

    /// <summary>顶栏会话按钮状态点是否点亮。</summary>
    public bool SessionDotOn => _sessionDotOn;

    /// <summary>顶栏会话按钮会话名。</summary>
    public string SessionName => _sessionName;

    /// <summary>顶栏会话按钮状态胶囊。</summary>
    public IReadOnlyList<PillState> SessionPills => _sessionPills;

    /// <summary>顶栏目标摘要主文本。</summary>
    public string TargetMain => _targetMain;

    /// <summary>顶栏目标摘要副文本。</summary>
    public string TargetSub => _targetSub;

    /// <summary>目标摘要主文本是否弱化（未选择目标时）。</summary>
    public bool TargetMuted => _targetMuted;

    /// <summary>目标摘要右侧通道专属图标（null 表示隐藏）。</summary>
    public string? TargetActionIcon => _targetActionIcon;

    /// <summary>目标摘要右侧通道专属图标悬停提示。</summary>
    public string TargetActionTip => _targetActionTip;

    /// <summary>目标摘要右侧通道专属图标命令。</summary>
    public ICommand? TargetActionCommand => _targetActionCommand;

    /// <summary>主题按钮图标名（sun / moon / monitor）。</summary>
    public string ThemeIcon => _themeIcon;

    /// <summary>主题按钮悬停提示。</summary>
    public string ThemeTip => _themeTip;

    /// <summary>顶栏 7 档强调色点。</summary>
    public IReadOnlyList<AccentDot> AccentDots => _accentDots;

    /// <summary>当前展开的面板分组键（<see cref="WorkspacePanelGroup"/> 名称；null 表示无）。</summary>
    public string? OpenMenuGroup => _openMenuGroup;

    /// <summary>状态栏采集点是否点亮。</summary>
    public bool StatusDotOn => _statusDotOn;

    /// <summary>状态栏采集状态文本。</summary>
    public string StatusCapture => _statusCapture;

    /// <summary>状态栏计数文本。</summary>
    public string StatusCounts => _statusCounts;

    /// <summary>状态栏显示文本。</summary>
    public string StatusDisplay => _statusDisplay;

    /// <summary>状态栏显示文本是否可见。</summary>
    public bool StatusDisplayVisible => _statusDisplayVisible;

    /// <summary>状态栏已拦截文本。</summary>
    public string StatusBlocked => _statusBlocked;

    /// <summary>状态栏已拦截是否可见。</summary>
    public bool StatusBlockedVisible => _statusBlockedVisible;

    /// <summary>状态栏已修改文本。</summary>
    public string StatusModified => _statusModified;

    /// <summary>状态栏已修改是否可见。</summary>
    public bool StatusModifiedVisible => _statusModifiedVisible;

    /// <summary>状态栏已发送文本。</summary>
    public string StatusSent => _statusSent;

    /// <summary>状态栏已发送是否可见。</summary>
    public bool StatusSentVisible => _statusSentVisible;

    /// <summary>状态栏右侧提示文本（忙碌 / 最近通知 / 默认文案）。</summary>
    public string StatusRight => _statusRight;

    /// <summary>状态栏右侧提示色调（muted / accent / bad / inf / ok）。</summary>
    public string StatusRightTone => _statusRightTone;

    /// <summary>打开命令面板命令。</summary>
    public RelayCommand OpenPaletteCommand { get; }

    /// <summary>开关命令面板命令（Ctrl+K）。</summary>
    public RelayCommand TogglePaletteCommand { get; }

    /// <summary>点击顶栏会话按钮命令（进入会话管理）。</summary>
    public RelayCommand SessionClickCommand { get; }

    /// <summary>折叠 / 展开左侧选择列表命令。</summary>
    public RelayCommand TogglePickerCommand { get; }

    /// <summary>打开配置中心命令。</summary>
    public RelayCommand OpenConfigCommand { get; }

    /// <summary>主题三态循环命令。</summary>
    public AsyncCommand CycleThemeCommand { get; }

    /// <summary>开关右侧功能坞命令。</summary>
    public RelayCommand ToggleDockCommand { get; }

    /// <summary>收起右侧功能坞命令。</summary>
    public RelayCommand CloseDockCommand { get; }

    /// <summary>功能坞「在面板工作台中打开」命令。</summary>
    public RelayCommand OpenInWorkbenchCommand { get; }

    /// <summary>关闭面板分组菜单命令。</summary>
    public RelayCommand CloseMenuCommand { get; }

    /// <summary>刷新当前页命令（F5）。</summary>
    public AsyncCommand RefreshCommand { get; }

    /// <summary>导出当前会话命令（工具栏「保存」/ Ctrl+E）。</summary>
    public AsyncCommand ExportCommand { get; }

    /// <summary>清空包表命令（带确认）。</summary>
    public AsyncCommand ClearCommand { get; }

    /// <summary>获取系统进程（应用选择器）命令。</summary>
    public AsyncCommand PickStartupAppsCommand { get; }

    /// <summary>启动外壳首屏加载并刷新外壳状态。</summary>
    public async Task LoadAsync()
    {
        await _commands.RunSafeAsync(() => _shell.LoadAsync()).ConfigureAwait(true);
        ApplyPage();
    }

    /// <summary>抓包轮询（每 500ms）：拉取实时包与目标条归属统计（失败只写 Warning，不影响抓包）。</summary>
    public async Task PollAsync()
    {
        if (!_shell.Capture.IsCapturing)
        {
            return;
        }

        await _commands.RunSafeAsync(() => _shell.Capture.PollAsync()).ConfigureAwait(true);
        await _commands.RunSafeAsync(() => _shell.TargetsBar.RefreshStatsAsync()).ConfigureAwait(true);
    }

    /// <summary>导航到指定页面。</summary>
    /// <param name="page">目标页面。</param>
    public void Navigate(ShellPage page) => _ui.Navigation.Navigate(page);

    /// <summary>按会话打开追踪流窗口（当前通道：实时 / 应用取抓包会话，Web 取库会话）。</summary>
    public void OpenFollowFromCurrent()
    {
        var sessionId = _shell.Page switch
        {
            ShellPage.Nic or ShellPage.App => _shell.Capture.SessionId,
            ShellPage.Web => _shell.Library.CurrentSessionId,
            _ => null,
        };
        if (sessionId is { } id)
        {
            _commands.OpenFollow(id);
        }
    }

    /// <summary>打开命令面板（顶栏搜索按钮 / Ctrl+K）。</summary>
    public void OpenPalette() => _palette.Open();

    /// <summary>开关命令面板。</summary>
    public void TogglePalette()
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

    /// <summary>开关右侧功能坞（工具栏「工具」/ 查询行「工具」/ 命令面板共用）。</summary>
    public void ToggleDock() => SetDock(!_dockOpen);

    /// <summary>设置右侧功能坞显隐。</summary>
    /// <param name="open">是否展开。</param>
    public void SetDock(bool open)
    {
        if (_dockOpen == open)
        {
            if (open)
            {
                RebuildDock();
            }

            return;
        }

        _dockOpen = open;
        OnPropertyChanged(nameof(DockOpen));
        SyncPanelActive();
        if (open)
        {
            RebuildDock();
        }
    }

    /// <summary>打开功能坞并切换到指定面板（工具栏分组菜单 / 命令面板 / 页签点击共用）。</summary>
    /// <param name="id">面板 id。</param>
    public void OpenDockPanel(string id)
    {
        _dockPanelId = id;
        CloseMenu();
        _dockOpen = true;
        OnPropertyChanged(nameof(DockOpen));
        RebuildDock();
        SyncPanelActive();
    }

    /// <summary>开关面板分组二级菜单。</summary>
    /// <param name="group">面板分组。</param>
    public void ToggleGroupMenu(WorkspacePanelGroup group)
    {
        var key = group.ToString();
        if (string.Equals(_openMenuGroup, key, StringComparison.Ordinal))
        {
            CloseMenu();
            return;
        }

        CloseMenu();
        _openMenuGroup = key;
        OnPropertyChanged(nameof(OpenMenuGroup));
        SyncMenuStates();
    }

    /// <summary>关闭面板分组二级菜单。</summary>
    public void CloseMenu()
    {
        if (_openMenuGroup is null)
        {
            return;
        }

        _openMenuGroup = null;
        OnPropertyChanged(nameof(OpenMenuGroup));
        SyncMenuStates();
    }

    /// <summary>命令面板「切换批量解码」：应用 / Web 页切换批量解码表，其他页先跳到应用页。</summary>
    public void ToggleBatchFromPalette()
    {
        if (_shell.Page == ShellPage.Web)
        {
            _web.ToggleBatch();
            return;
        }

        if (_shell.Page != ShellPage.App)
        {
            _shell.Navigate(ShellPage.App);
        }

        _app.ToggleBatch();
    }

    /// <summary>命令面板「打开字节查看器」：网卡 / 应用 / Web 页切换底部检查面板，其他页跳到网卡页。</summary>
    public void ToggleInspectFromPalette()
    {
        switch (_shell.Page)
        {
            case ShellPage.Nic:
                _nic.ToggleInspect();
                break;
            case ShellPage.App:
                _app.ToggleInspect();
                break;
            case ShellPage.Web:
                _web.ToggleInspect();
                break;
            default:
                _shell.Navigate(ShellPage.Nic);
                break;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _noticeCts?.Cancel();
        _noticeCts?.Dispose();
        _shell.TargetsBar.AttachPicker(null);
        _shell.TargetsBar.AttachDiagnosticsOpener(null);
        if (_shell.AttributionDiagnostics is { } diagnostics)
        {
            diagnostics.AttachExportPathPicker(null);
            diagnostics.AttachComponentGuide(null);
        }

        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
    }

    private void TogglePicker() => _picker.ToggleCollapsed();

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

        CloseMenu();
        foreach (var bar in Toolbars)
        {
            bar.IsVisible = _shell.IsChannelPage && page switch
            {
                ShellPage.Nic => bar.Mode == "nic",
                ShellPage.App => bar.Mode == "app",
                _ => bar.Mode == "web",
            };
        }

        _picker.Update();
        OnPropertyChanged(nameof(Page));
        OnPropertyChanged(nameof(IsChannelPage));
        OnPropertyChanged(nameof(ShowPicker));
        OnPropertyChanged(nameof(DockOpen));
        UpdateChrome();
        if (_dockOpen && _shell.IsChannelPage)
        {
            RebuildDock();
        }
    }

    private void ApplyNav()
    {
        var capturing = _shell.Capture.IsCapturing;
        foreach (var item in RailItems)
        {
            item.IsSelected = item.Page == _shell.Page;
            if (item.Channel is not null)
            {
                item.LiveOn = item.Channel switch
                {
                    "nic" => capturing && !_shell.Capture.IsAppMode,
                    "app" => capturing && _shell.Capture.IsAppMode,
                    _ => false,
                };
            }

            if (item.HasBadge)
            {
                item.BadgeText = _shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture);
                item.BadgeVisible = true;
            }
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
            var page = _shell.Page;
            var capturing = _shell.Capture.IsCapturing;
            var channel = page switch
            {
                ShellPage.App => "应用通道",
                ShellPage.Web => "Web 通道",
                ShellPage.Nic => "网卡通道",
                _ => _shell.Capture.LastCaptureChannel,
            };

            UpdateSessionButton(page, capturing, channel);
            UpdateTargetSummary(page, capturing, channel);
            ApplyNav();

            // 状态栏
            SetField(ref _statusDotOn, capturing, nameof(StatusDotOn));
            var packets = page == ShellPage.Web ? _shell.Library.PacketRows : _shell.Capture.Packets;
            var displayed = page switch
            {
                ShellPage.Nic => _nic.DisplayedCount,
                ShellPage.App => _app.DisplayedCount,
                ShellPage.Web => _web.DisplayedCount,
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
                SetField(ref _statusCapture, $"{(capturing ? "抓包中" : "已停止")} · {channel}", nameof(StatusCapture));
                SetField(ref _statusCounts, $"数据包总数：{packets.Count.ToString(CultureInfo.InvariantCulture)} 个", nameof(StatusCounts));
                SetField(ref _statusDisplay, $"总字节数：{totalBytes.ToString(CultureInfo.InvariantCulture)} · 显示 {displayed.ToString(CultureInfo.InvariantCulture)} · {nics}", nameof(StatusDisplay));
                SetField(ref _statusDisplayVisible, true, nameof(StatusDisplayVisible));
                SetField(ref _statusBlockedVisible, false, nameof(StatusBlockedVisible));
                SetField(ref _statusModifiedVisible, false, nameof(StatusModifiedVisible));
                SetField(ref _statusSentVisible, false, nameof(StatusSentVisible));
            }
            else
            {
                SetField(ref _statusCapture, $"当前配置：默认配置 · {(capturing ? "抓包中" : "已停止")} · {channel}", nameof(StatusCapture));
                SetField(ref _statusCounts, $"已捕获 {packets.Count.ToString(CultureInfo.InvariantCulture)}", nameof(StatusCounts));
                SetField(ref _statusDisplay, $"已显示 {displayed.ToString(CultureInfo.InvariantCulture)}", nameof(StatusDisplay));
                SetField(ref _statusDisplayVisible, true, nameof(StatusDisplayVisible));
                SetField(ref _statusBlocked, $"已拦截 {blocked.ToString(CultureInfo.InvariantCulture)}", nameof(StatusBlocked));
                SetField(ref _statusModified, $"已修改 {modified.ToString(CultureInfo.InvariantCulture)}", nameof(StatusModified));
                SetField(ref _statusSent, $"已发送 {sent.ToString(CultureInfo.InvariantCulture)}", nameof(StatusSent));
                SetField(ref _statusBlockedVisible, true, nameof(StatusBlockedVisible));
                SetField(ref _statusModifiedVisible, true, nameof(StatusModifiedVisible));
                SetField(ref _statusSentVisible, true, nameof(StatusSentVisible));
            }

            foreach (var toggle in ServiceToggles)
            {
                toggle.IsOn = IsServiceOn(toggle.Key);
            }

            if (_shell.IsChannelPage)
            {
                UpdateToolbar();
            }

            if (_dockOpen && _shell.IsChannelPage)
            {
                SetField(ref _dockFooterRight, capturing ? "采集运行中" : "采集已停止", nameof(DockFooterRight));
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateSessionButton(ShellPage page, bool capturing, string channel)
    {
        if (page == ShellPage.Web)
        {
            var session = _shell.Library.SelectedSession;
            SetField(ref _sessionDotOn, session is not null, nameof(SessionDotOn));
            SetField(ref _sessionName, session?.Name ?? "未选择会话", nameof(SessionName));
            SetField(ref _sessionPills, session is null ? [new PillState("Web 通道"), new PillState("未选择")] : [new PillState("Web 通道"), new PillState("只读", true)], nameof(SessionPills));
            return;
        }

        SetField(ref _sessionDotOn, capturing, nameof(SessionDotOn));
        var name = _shell.Capture.SessionId is { } id ? $"抓包会话 #{id.ToString(CultureInfo.InvariantCulture)}" : "未开始会话";
        SetField(ref _sessionName, name, nameof(SessionName));
        SetField(ref _sessionPills, [new PillState(channel), capturing ? new PillState("抓包中") : new PillState("已停止")], nameof(SessionPills));
    }

    private void UpdateTargetSummary(ShellPage page, bool capturing, string channel)
    {
        var capture = _shell.Capture;
        string main;
        string sub;
        var muted = false;
        string? actionIcon;
        var actionTip = string.Empty;
        ICommand? actionCommand;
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
                actionIcon = "sliders";
                actionTip = "网卡与捕获过滤器（配置中心）";
                actionCommand = OpenConfigCommand;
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

                actionIcon = "apps";
                actionTip = "获取系统进程：选择一个或多个程序";
                actionCommand = PickStartupAppsCommand;
                break;
            }

            case ShellPage.Web:
            {
                var session = _shell.Library.SelectedSession;
                main = $"Web 代理 · {capture.ProxyPortText}";
                sub = $"代理 {(capture.ProxyEnabled ? "开" : "关")} · 系统代理 {(capture.SystemProxyEnabled ? "开" : "关")} · 会话 {_shell.Library.SessionItems.Count.ToString(CultureInfo.InvariantCulture)} 个{(session is null ? string.Empty : " · " + session.Name)}";
                actionIcon = "gear";
                actionTip = "代理设置（配置中心）";
                actionCommand = OpenConfigCommand;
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
                actionIcon = null;
                actionCommand = null;
                break;
            }
        }

        SetField(ref _targetMain, main, nameof(TargetMain));
        SetField(ref _targetSub, sub, nameof(TargetSub));
        SetField(ref _targetMuted, muted, nameof(TargetMuted));
        SetField(ref _targetActionIcon, actionIcon, nameof(TargetActionIcon));
        SetField(ref _targetActionTip, actionTip, nameof(TargetActionTip));
        SetField(ref _targetActionCommand, actionCommand, nameof(TargetActionCommand));
    }

    private void UpdateToolbar()
    {
        foreach (var bar in Toolbars)
        {
            foreach (var tool in bar.Tools)
            {
                tool.RefreshState();
            }
        }
    }

    private void RebuildDock()
    {
        var panels = WorkspacePanelCatalog.Descriptors;
        var active = panels.FirstOrDefault(panel => string.Equals(panel.Id, _dockPanelId, StringComparison.Ordinal)) ?? panels[0];
        _dockPanelId = active.Id;
        var channel = _shell.Page switch
        {
            ShellPage.Nic => "网卡",
            ShellPage.App => "应用",
            ShellPage.Web => "Web",
            _ => "网卡",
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

        var tabs = new List<DockTabItem>(panels.Count);
        foreach (var panel in panels)
        {
            var id = panel.Id;
            var tab = new DockTabItem(
                this,
                panel.Id,
                panel.Title,
                string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey,
                WorkspacePanelCatalog.GroupLabel(panel.Group),
                string.Equals(id, active.Id, StringComparison.Ordinal));
            tabs.Add(tab);
        }

        SetField(ref _dockPanelId, active.Id, nameof(DockPanelId));
        SetField(ref _dockTabs, tabs, nameof(DockTabs));
        SetField(ref _dockIcon, string.IsNullOrEmpty(active.IconKey) ? "cube" : active.IconKey, nameof(DockIcon));
        SetField(ref _dockTitle, active.Title, nameof(DockTitle));
        SetField(ref _dockGroupLabel, WorkspacePanelCatalog.GroupLabel(active.Group), nameof(DockGroupLabel));
        SetField(ref _dockDescription, DescribePanel(active), nameof(DockDescription));
        SetField(ref _dockKv,
        [
            new KvRow("分组", WorkspacePanelCatalog.GroupLabel(active.Group)),
            new KvRow("标识", active.Id),
            new KvRow("模块", active.ModuleId ?? "内置"),
            new KvRow("能力", active.RequiredCapability ?? "无"),
        ], nameof(DockKv));
        SetField(ref _dockFooterLeft, $"{index.ToString(CultureInfo.InvariantCulture)} / {panels.Count.ToString(CultureInfo.InvariantCulture)} · {channel}通道", nameof(DockFooterLeft));
        SetField(ref _dockFooterRight, _shell.Capture.IsCapturing ? "采集运行中" : "采集已停止", nameof(DockFooterRight));
    }

    private void SyncPanelActive()
    {
        foreach (var menu in GroupMenus)
        {
            foreach (var item in menu.Items)
            {
                item.IsActive = _dockOpen && string.Equals(item.Id, _dockPanelId, StringComparison.Ordinal);
            }
        }
    }

    private void SyncMenuStates()
    {
        foreach (var menu in GroupMenus)
        {
            menu.IsOpen = string.Equals(menu.Group.ToString(), _openMenuGroup, StringComparison.Ordinal);
        }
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

    // ───────────────────────── 服务开关与通知位 ─────────────────────────

    private bool IsServiceOn(string key) => key == "proxy" ? _shell.Capture.ProxyEnabled : _svcState.GetValueOrDefault(key);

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

        foreach (var toggle in ServiceToggles)
        {
            toggle.IsOn = IsServiceOn(toggle.Key);
        }

        UpdateChrome();
    }

    private void UpdateStatusRight()
    {
        if (_ui.Busy.IsBusy)
        {
            SetField(ref _statusRight, $"{_ui.Busy.Title} · {_ui.Busy.Percent}%", nameof(StatusRight));
            SetField(ref _statusRightTone, "accent", nameof(StatusRightTone));
        }
        else if (_noticeText is not null)
        {
            SetField(ref _statusRight, _noticeText, nameof(StatusRight));
            SetField(ref _statusRightTone, _noticeTone, nameof(StatusRightTone));
        }
        else
        {
            SetField(ref _statusRight, "NetLens 桌面 · 本地处理", nameof(StatusRight));
            SetField(ref _statusRightTone, "muted", nameof(StatusRightTone));
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) => _dispatcher.Post(UpdateStatusRight);

    private void OnNotified(object? sender, UiNotification notification)
    {
        _noticeText = $"{LevelLabel(notification.Level)} · {notification.Code} · {notification.Message}";
        _noticeTone = notification.Level switch
        {
            UiNotificationLevel.Error => "bad",
            UiNotificationLevel.Warning => "inf",
            UiNotificationLevel.Success => "ok",
            _ => "muted",
        };
        _noticeCts?.Cancel();
        _noticeCts?.Dispose();
        _noticeCts = new CancellationTokenSource();
        _ = ExpireNoticeAsync(_noticeCts.Token);
        UpdateStatusRight();
    }

    private async Task ExpireNoticeAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(6000, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            _noticeText = null;
            UpdateStatusRight();
        });
    }

    private static string LevelLabel(UiNotificationLevel level) => level switch
    {
        UiNotificationLevel.Success => "成功",
        UiNotificationLevel.Warning => "警告",
        UiNotificationLevel.Error => "错误",
        _ => "信息",
    };

    // ───────────────────────── 主题与强调色 ─────────────────────────

    private void RefreshThemeState()
    {
        var (icon, label) = _ui.Theme.Appearance switch
        {
            UiAppearance.Light => ("sun", "亮色"),
            UiAppearance.Dark => ("moon", "暗色"),
            _ => ("monitor", "跟随系统"),
        };
        SetField(ref _themeIcon, icon, nameof(ThemeIcon));
        SetField(ref _themeTip, $"主题：{label}（点击切换 跟随系统 / 亮色 / 暗色）", nameof(ThemeTip));
    }

    private void RebuildAccentDots()
    {
        var dark = UiTheme.IsDark;
        var dots = new List<AccentDot>(UiTheme.AccentPresets.Count);
        foreach (var preset in UiTheme.AccentPresets)
        {
            var hex = preset.Id.Length == 0
                ? (dark ? "#4CC2FF" : "#0067C0")
                : (dark ? preset.Dark![0] : preset.Light![0]);
            dots.Add(new AccentDot(
                preset.Id,
                preset.Name,
                hex,
                string.Equals(preset.Id, UiTheme.AccentId, StringComparison.Ordinal),
                new RelayCommand(() => _commands.SetAccent(preset.Id))));
        }

        SetField(ref _accentDots, dots, nameof(AccentDots));
    }

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        RefreshThemeState();
        RebuildAccentDots();
        RecreateRequested?.Invoke(this, EventArgs.Empty);
    }

    // ───────────────────────── 事件处理 ─────────────────────────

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
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                UpdateChrome();
            }
        });
    }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.SessionId) or nameof(CaptureViewModel.StatisticsText))
        {
            UpdateChrome();
            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.SelectedInterface) or nameof(CaptureViewModel.SelectedInterfaces) or nameof(CaptureViewModel.SelectedApp) or nameof(CaptureViewModel.SelectedMode) or nameof(CaptureViewModel.DriverText) or nameof(CaptureViewModel.HasAppSelection))
        {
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

    private void OnWorkbenchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureWorkbenchViewModel.DisplayedCount) || e.PropertyName == nameof(TxnWorkbenchViewModel.DisplayedCount))
        {
            UpdateChrome();
        }
    }

    private void OnPickerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChannelPickerViewModel.Visible) || e.PropertyName == nameof(ChannelPickerViewModel.Collapsed))
        {
            SetField(ref _pickerToggleActive, _picker.Visible && !_picker.Collapsed, nameof(PickerToggleActive));
            SetField(ref _pickerToggleTip, _picker.Collapsed ? "显示左侧列表" : "隐藏左侧列表，让抓包区更宽", nameof(PickerToggleTip));
            OnPropertyChanged(nameof(ShowPicker));
        }
    }

    private void SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(propertyName);
    }

    private static Unsubscriber Watch(INotifyPropertyChanged source, PropertyChangedEventHandler handler)
    {
        source.PropertyChanged += handler;
        return new Unsubscriber(() => source.PropertyChanged -= handler);
    }

    // ───────────────────────── 装配：图标轨 / 工具栏 / 菜单 / 调色板 ─────────────────────────

    private IReadOnlyList<RailItem> BuildRailItems() =>
    [
        new(this, ShellPage.Nic, "抓包工作台", "pulse", "nic", hasBadge: false),
        new(this, ShellPage.App, "应用抓包", "apps", "app", hasBadge: false),
        new(this, ShellPage.Web, "Web 抓包", "share", "web", hasBadge: false),
        new(this, ShellPage.Diag, "归属诊断", "diag", null, hasBadge: false),
        new(this, ShellPage.WeChat, "微信小程序", "cube", null, hasBadge: false),
        new(this, ShellPage.Sessions, "会话", "clock", null, hasBadge: true),
        new(this, ShellPage.Config, "配置", "gear", null, hasBadge: false),
    ];

    private List<ServiceToggleState> BuildServiceToggles()
    {
        var items = new List<ServiceToggleState>();
        foreach (var (key, label) in new[] { ("proxy", "代理"), ("api", "API"), ("webhook", "WebHook"), ("mcp", "MCP") })
        {
            var capturedKey = key;
            var capturedLabel = label;
            items.Add(new ServiceToggleState(
                key,
                label,
                IsServiceOn(key),
                new AsyncCommand(() => ToggleServiceAsync(capturedKey, capturedLabel))));
        }

        return items;
    }

    private (IReadOnlyList<ToolbarState> Bars, IReadOnlyList<GroupMenuState> Menus) BuildToolbars()
    {
        var capture = _shell.Capture;
        var menus = new List<GroupMenuState>();
        foreach (var (group, label) in MenuGroups)
        {
            var items = WorkspacePanelCatalog.Descriptors
                .Where(panel => panel.Group == group)
                .Select(panel => new MenuItemState(this, panel))
                .ToList();
            if (items.Count == 0)
            {
                continue;
            }

            menus.Add(new GroupMenuState(this, group, label, items));
        }

        ToolButtonState Tool(string label, string icon, ICommand command, bool primary = false, Func<bool>? enabled = null, Func<bool>? on = null, bool sepBefore = false)
        {
            var capturedLabel = label;
            return new ToolButtonState(label, icon, command, primary, enabled, on, $"工具栏：{capturedLabel}", sepBefore);
        }

        var nic = new List<ToolButtonState>
        {
            Tool("开始抓包", "play", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StartAsync())), primary: true, enabled: () => !capture.IsCapturing),
            Tool("停止抓包", "stop", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync())), enabled: () => capture.IsCapturing),
            Tool("分析文件", "menu", new RelayCommand(() => Navigate(ShellPage.Sessions)), sepBefore: true),
            Tool("保存", "check", ExportCommand),
            Tool("捕获过滤…", "sliders", new RelayCommand(() => Navigate(ShellPage.Config)), sepBefore: true),
            Tool("断点", "sliders", new RelayCommand(() => Navigate(ShellPage.Config))),
        };

        var app = new List<ToolButtonState>
        {
            Tool("获取进程", "apps", PickStartupAppsCommand),
            Tool("启动", "play", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StartAsync())), primary: true, enabled: () => !capture.IsCapturing, sepBefore: true),
            Tool("停止", "stop", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync())), enabled: () => capture.IsCapturing),
            Tool("挂机", "pulse", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync())), enabled: () => capture.IsCapturing),
            Tool("重开", "pulse", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.RestartAsync()))),
            Tool("清空", "x", ClearCommand, enabled: () => capture.Packets.Count > 0),
            Tool("断点", "sliders", new RelayCommand(() => Navigate(ShellPage.Config))),
        };

        var web = new List<ToolButtonState>
        {
            Tool($"代理 {capture.ProxyPortText}", "share", new RelayCommand(() => Navigate(ShellPage.Config))),
            Tool("启动", "play", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StartAsync())), primary: true, enabled: () => !capture.IsCapturing, sepBefore: true),
            Tool("停止", "stop", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync())), enabled: () => capture.IsCapturing),
            Tool("挂机", "pulse", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync())), enabled: () => capture.IsCapturing),
            Tool("重开", "pulse", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.RestartAsync()))),
            Tool("清空", "x", ClearCommand, enabled: () => capture.Packets.Count > 0),
            Tool("断点", "sliders", new RelayCommand(() => Navigate(ShellPage.Config))),
        };

        return (
            [
                new ToolbarState("nic", nic, menus),
                new ToolbarState("app", app, menus),
                new ToolbarState("web", web, menus),
            ],
            menus);
    }

    private List<PaletteItem> BuildPaletteItems()
    {
        var commands = new List<PaletteItem>
        {
            Page("page:workspace", "抓包工作台", "网卡通道 · easytshark 布局", "pulse", "page workspace nic", ShellPage.Nic),
            Page("page:apps", "应用抓包", "应用通道 · 进程定向抓包", "apps", "page apps app", ShellPage.App),
            Page("page:web", "Web 抓包", "Web 通道 · 本地代理 + HTTPS 解密", "share", "page web", ShellPage.Web),
            Page("page:diag", "归属诊断", "归属质量分布与组件状态", "diag", "page diag", ShellPage.Diag),
            Page("page:wechat", "微信与小程序", "§32 专项工作台", "cube", "page wechat", ShellPage.WeChat),
            Page("page:panels", "面板工作台", "工作区 20+ 面板集中入口", "panel", "page panels workspace", ShellPage.Panels),
            Page("page:toolbox", "协议工具箱", "编解码 / 校验 / 时间戳等工具", "sliders", "page toolbox", ShellPage.Toolbox),
            Page("page:plugins", "插件中心", "插件安装与状态", "cube", "page plugins", ShellPage.Plugins),
            Page("page:sessions", "会话管理", "切换 / 新建 / 导出会话", "clock", "page sessions", ShellPage.Sessions),
            Page("page:config", "配置中心", "捕获 / 代理 / 外观 / 快捷键 F4", "gear", "page config", ShellPage.Config),
        };

        foreach (var panel in WorkspacePanelCatalog.Descriptors)
        {
            var id = panel.Id;
            var groupLabel = WorkspacePanelCatalog.GroupLabel(panel.Group);
            commands.Add(new PaletteItem(
                "打开面板",
                $"panel:{id}",
                panel.Title,
                $"{groupLabel} · 右侧功能坞",
                string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey,
                $"panel {id} {panel.Group}",
                new RelayCommand(() => OpenDockPanel(id))));
        }

        var capture = _shell.Capture;
        commands.AddRange(
        [
            new PaletteItem("常用动作", "act:capture-start", "开始 / 继续抓包", "启动当前通道采集 F5", "play", "start capture f5", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StartAsync()))),
            new PaletteItem("常用动作", "act:capture-stop", "停止抓包", "停止当前通道采集 F6", "stop", "stop capture f6", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync()))),
            new PaletteItem("常用动作", "act:capture-pause", "挂机（暂停采集）", "会话与已捕获包保持", "pulse", "pause", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StopAsync()))),
            new PaletteItem("常用动作", "act:capture-restart", "重新开始", "清空本通道当前会话并重新采集 F7", "refresh", "restart f7", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.RestartAsync()))),
            new PaletteItem("常用动作", "act:capture-clear", "清空当前会话", "清空本通道当前会话的包", "x", "clear", ClearCommand),
            new PaletteItem("常用动作", "dialog:nic", "捕获过滤…", "网卡与 BPF 捕获过滤器", "sliders", "nic bpf filter", new RelayCommand(() => Navigate(ShellPage.Config))),
            new PaletteItem("常用动作", "dialog:procs", "获取系统进程", "选择应用抓包目标进程", "apps", "process app", PickStartupAppsCommand),
            new PaletteItem("常用动作", "dialog:proxy", "代理设置", "Web 通道代理监听与上游", "gear", "proxy web", new RelayCommand(() => Navigate(ShellPage.Config))),
            new PaletteItem("常用动作", "dialog:sessions", "会话管理", "切换 / 新建 / 导出会话", "clock", "session", new RelayCommand(() => Navigate(ShellPage.Sessions))),
            new PaletteItem("常用动作", "dialog:config", "配置中心", "捕获 / 代理 / 外观 / 快捷键 F4", "gear", "config f4", new RelayCommand(() => Navigate(ShellPage.Config))),
            new PaletteItem("常用动作", "act:sess-new", "新建会话", "在当前通道新建会话并开始采集", "plus", "new session", new AsyncCommand(() => _commands.RunSafeAsync(() => capture.StartAsync()))),
            new PaletteItem("常用动作", "act:sess-save", "保存当前会话", "落盘（append-only + Checkpoint）", "check", "save session", new RelayCommand(() => Navigate(ShellPage.Sessions))),
            new PaletteItem("常用动作", "act:sess-export", "导出当前会话", "按存储配置导出当前通道会话", "share", "export session", ExportCommand),
            new PaletteItem("常用动作", "act:toggle-picker", "显示 / 隐藏左侧列表", "把宽度让给抓包区（网卡 / 应用页）", "panel", "picker list", TogglePickerCommand),
            new PaletteItem("常用动作", "act:txn-batch", "切换批量解码", "应用 / Web 通道：封包列表 ↔ 批量解码", "cube", "batch decode", new RelayCommand(ToggleBatchFromPalette)),
            new PaletteItem("常用动作", "act:bin", "打开字节查看器", "当前包的 Hex / 文本双栏视图 Ctrl+Shift+B", "search", "hex bin viewer", new RelayCommand(ToggleInspectFromPalette)),
            new PaletteItem("常用动作", "act:theme", "切换主题（亮色 / 暗色 / 跟随系统）", "三态循环切换", "sun", "theme dark light system", CycleThemeCommand),
            new PaletteItem("常用动作", "act:dock-open", "展开右侧功能坞", "显示当前面板", "panel", "dock open", new RelayCommand(() => SetDock(true))),
            new PaletteItem("常用动作", "act:dock-close", "收起右侧功能坞", "隐藏当前面板", "x", "dock close", new RelayCommand(() => SetDock(false))),
        ]);
        return commands;

        PaletteItem Page(string id, string label, string hint, string icon, string keywords, ShellPage page) =>
            new("跳转页面", id, label, hint, icon, keywords, new RelayCommand(() => Navigate(page)));
    }

    // ───────────────────────── 嵌套条目视图模型 ─────────────────────────

    /// <summary>图标轨条目。</summary>
    internal sealed class RailItem : ObservableObject
    {
        private bool _isSelected;
        private bool _liveOn;
        private string _badgeText = "0";
        private bool _badgeVisible;

        internal RailItem(ShellChromeViewModel owner, ShellPage page, string label, string icon, string? channel, bool hasBadge)
        {
            Page = page;
            Label = label;
            Icon = icon;
            Channel = channel;
            HasBadge = hasBadge;
            Tooltip = channel is null ? label : $"{label} · {(channel == "nic" ? "网卡" : channel == "app" ? "应用" : "Web")}通道";
            SelectCommand = new RelayCommand(() => owner.Navigate(page));
        }

        /// <summary>目标页面。</summary>
        public ShellPage Page { get; }

        /// <summary>标签（10px）。</summary>
        public string Label { get; }

        /// <summary>图标名。</summary>
        public string Icon { get; }

        /// <summary>通道键（nic / app / web；非通道条目为 null）。</summary>
        public string? Channel { get; }

        /// <summary>是否带数量徽标（会话条目）。</summary>
        public bool HasBadge { get; }

        /// <summary>悬停提示。</summary>
        public string Tooltip { get; }

        /// <summary>点击选择命令。</summary>
        public ICommand SelectCommand { get; }

        /// <summary>是否当前页。</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        /// <summary>是否通道条目（右上带采集点）。</summary>
        public bool IsLive => Channel is not null;

        /// <summary>采集点是否点亮（采集中）。</summary>
        public bool LiveOn
        {
            get => _liveOn;
            set => SetProperty(ref _liveOn, value);
        }

        /// <summary>徽标文本（会话数量）。</summary>
        public string BadgeText
        {
            get => _badgeText;
            set => SetProperty(ref _badgeText, value);
        }

        /// <summary>徽标是否可见。</summary>
        public bool BadgeVisible
        {
            get => _badgeVisible;
            set => SetProperty(ref _badgeVisible, value);
        }
    }

    /// <summary>工具栏按钮状态。</summary>
    internal sealed class ToolButtonState : ObservableObject
    {
        private readonly Func<bool>? _enabled;
        private readonly Func<bool>? _on;
        private bool _isEnabled;
        private bool _isOn;

        internal ToolButtonState(string label, string icon, ICommand command, bool primary, Func<bool>? enabled, Func<bool>? on, string tooltip, bool separatorBefore)
        {
            Label = label;
            Icon = icon;
            Command = command;
            IsPrimary = primary;
            _enabled = enabled;
            _on = on;
            Tooltip = tooltip;
            SeparatorBefore = separatorBefore;
            _isEnabled = enabled?.Invoke() ?? true;
            _isOn = on?.Invoke() ?? false;
        }

        /// <summary>按钮文字。</summary>
        public string Label { get; }

        /// <summary>图标名。</summary>
        public string Icon { get; }

        /// <summary>是否主按钮（主色底）。</summary>
        public bool IsPrimary { get; }

        /// <summary>悬停提示。</summary>
        public string Tooltip { get; }

        /// <summary>前面是否带竖分隔。</summary>
        public bool SeparatorBefore { get; }

        /// <summary>点击命令。</summary>
        public ICommand Command { get; }

        /// <summary>是否可用。</summary>
        public bool IsEnabled
        {
            get => _isEnabled;
            private set => SetProperty(ref _isEnabled, value);
        }

        /// <summary>是否激活态（切换类按钮）。</summary>
        public bool IsOn
        {
            get => _isOn;
            private set => SetProperty(ref _isOn, value);
        }

        /// <summary>按当前采集状态刷新可用性与激活态。</summary>
        public void RefreshState()
        {
            IsEnabled = _enabled?.Invoke() ?? true;
            if (_on is not null)
            {
                IsOn = _on();
            }
        }
    }

    /// <summary>单通道工具栏状态。</summary>
    internal sealed class ToolbarState : ObservableObject
    {
        private bool _isVisible;

        internal ToolbarState(string mode, IReadOnlyList<ToolButtonState> tools, IReadOnlyList<GroupMenuState> menus)
        {
            Mode = mode;
            Tools = tools;
            Menus = menus;
        }

        /// <summary>通道键（nic / app / web）。</summary>
        public string Mode { get; }

        /// <summary>左侧动作按钮。</summary>
        public IReadOnlyList<ToolButtonState> Tools { get; }

        /// <summary>右侧面板分组菜单。</summary>
        public IReadOnlyList<GroupMenuState> Menus { get; }

        /// <summary>当前通道工具栏是否可见。</summary>
        public bool IsVisible
        {
            get => _isVisible;
            set => SetProperty(ref _isVisible, value);
        }
    }

    /// <summary>面板分组二级菜单状态。</summary>
    internal sealed class GroupMenuState : ObservableObject
    {
        private bool _isOpen;

        internal GroupMenuState(ShellChromeViewModel owner, WorkspacePanelGroup group, string label, IReadOnlyList<MenuItemState> items)
        {
            Group = group;
            Label = label;
            Items = items;
            ToggleCommand = new RelayCommand(() => owner.ToggleGroupMenu(group));
        }

        /// <summary>面板分组。</summary>
        public WorkspacePanelGroup Group { get; }

        /// <summary>菜单按钮文字（检查 / 分析 / 改写 / 发送 / 服务 / 工具 / 系统）。</summary>
        public string Label { get; }

        /// <summary>面板条目。</summary>
        public IReadOnlyList<MenuItemState> Items { get; }

        /// <summary>悬停提示。</summary>
        public string Tooltip => $"面板分组：{Label}（点选面板在右侧功能坞展开）";

        /// <summary>点击开关菜单命令。</summary>
        public ICommand ToggleCommand { get; }

        /// <summary>菜单是否展开。</summary>
        public bool IsOpen
        {
            get => _isOpen;
            set => SetProperty(ref _isOpen, value);
        }
    }

    /// <summary>面板二级菜单条目。</summary>
    internal sealed class MenuItemState : ObservableObject
    {
        private bool _isActive;

        internal MenuItemState(ShellChromeViewModel owner, WorkspacePanelDescriptor panel)
        {
            Id = panel.Id;
            Title = panel.Title;
            Icon = string.IsNullOrEmpty(panel.IconKey) ? "cube" : panel.IconKey;
            GroupLabel = WorkspacePanelCatalog.GroupLabel(panel.Group);
            Command = new RelayCommand(() => owner.OpenDockPanel(Id));
        }

        /// <summary>面板 id。</summary>
        public string Id { get; }

        /// <summary>面板标题。</summary>
        public string Title { get; }

        /// <summary>图标名。</summary>
        public string Icon { get; }

        /// <summary>分组标签。</summary>
        public string GroupLabel { get; }

        /// <summary>点击打开面板命令。</summary>
        public ICommand Command { get; }

        /// <summary>是否为功能坞当前面板（高亮）。</summary>
        public bool IsActive
        {
            get => _isActive;
            set => SetProperty(ref _isActive, value);
        }
    }

    /// <summary>功能坞页签。</summary>
    internal sealed class DockTabItem : ObservableObject
    {
        internal DockTabItem(ShellChromeViewModel owner, string id, string title, string icon, string groupLabel, bool isActive)
        {
            Id = id;
            Title = title;
            Icon = icon;
            GroupLabel = groupLabel;
            IsActive = isActive;
            Tooltip = $"{title} · {groupLabel}";
            SelectCommand = new RelayCommand(() => owner.OpenDockPanel(id));
        }

        /// <summary>面板 id。</summary>
        public string Id { get; }

        /// <summary>面板标题。</summary>
        public string Title { get; }

        /// <summary>图标名。</summary>
        public string Icon { get; }

        /// <summary>分组标签。</summary>
        public string GroupLabel { get; }

        /// <summary>悬停提示（「标题 · 分组」）。</summary>
        public string Tooltip { get; }

        /// <summary>是否当前页签。</summary>
        public bool IsActive { get; }

        /// <summary>点击切换命令。</summary>
        public ICommand SelectCommand { get; }
    }

    /// <summary>状态栏服务开关。</summary>
    internal sealed class ServiceToggleState : ObservableObject
    {
        private bool _isOn;

        internal ServiceToggleState(string key, string label, bool isOn, ICommand toggleCommand)
        {
            Key = key;
            Label = label;
            _isOn = isOn;
            ToggleCommand = toggleCommand;
            Tooltip = $"{label}：点击启停（二次确认）";
        }

        /// <summary>服务键（proxy / api / webhook / mcp）。</summary>
        public string Key { get; }

        /// <summary>显示标签。</summary>
        public string Label { get; }

        /// <summary>悬停提示。</summary>
        public string Tooltip { get; }

        /// <summary>点击切换命令（二次确认）。</summary>
        public ICommand ToggleCommand { get; }

        /// <summary>是否开启。</summary>
        public bool IsOn
        {
            get => _isOn;
            set => SetProperty(ref _isOn, value);
        }
    }

    /// <summary>顶栏强调色预设圆点。</summary>
    internal sealed record AccentDot(string Id, string Name, string Hex, bool Selected, ICommand SelectCommand)
    {
        /// <summary>悬停提示。</summary>
        public string Tooltip => $"强调色：{Name}";
    }

    private sealed class Unsubscriber(Action action) : IDisposable
    {
        private Action? _action = action;

        public void Dispose()
        {
            _action?.Invoke();
            _action = null;
        }
    }
}
