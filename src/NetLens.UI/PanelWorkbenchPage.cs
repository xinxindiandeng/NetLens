namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Workspaces;
using NetLens.Services.Query;
using NetLens.UI.Services;

/// <summary>
/// 面板工作台页（UI 规范 §26.3 / §26.4）：左侧 7 组面板清单（折叠与显隐按布局记忆），
/// 右侧当前面板内容（三态：loading / empty / error）。已具备能力的 21 个面板全部落真实内容
/// （详情 / 封包 / 主页 / 流量统计 / 封包比对 / 日志 / 工具箱 / 解码器 / 取值器 / 发送器 / HTTP 发送器 / API / MCP / 更新 / AI Provider / WebHook / 转发器
/// + 拦截 / 修改 / 回复 / 重定向 4 个规则面板）。
/// </summary>
internal sealed class PanelWorkbenchPage
{
    private const int PickerLimit = 200;

    private static readonly (string Gesture, string Text)[] Shortcuts =
    [
        ("Ctrl+O", "会话管理 · 导入"),
        ("Ctrl+E", "会话 · 导出"),
        ("F5", "当前页刷新"),
        ("Ctrl+Shift+F", "追踪流"),
        ("Ctrl+F", "详情 · 查找字节"),
        ("F3", "下一处命中"),
        ("Esc", "关闭浮动条"),
    ];

    private readonly ShellViewModel _shell;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly PanelWorkbenchViewModel _vm;
    private readonly TrafficStatsService _stats = new();
    private readonly StackPanel _navStack = new() { Spacing = 1 };
    private readonly Dictionary<string, (Border Row, Border Indicator, TextBlock Label)> _navRows = [];
    private readonly Grid _contentHost = new();
    private readonly TextBlock _title;
    private readonly Border _groupTag;
    private readonly Border _statusTag;
    private readonly TextBlock _desc;
    private readonly DetailDock _dock;
    private readonly Grid _packetWorkspace;
    private readonly ObservableCollection<PacketRowDto> _pickerRows = [];
    private readonly TextBlock _pickerInfo;
    private readonly ScrollViewer _homeScroll;
    private readonly StackPanel _homeBody = new() { Spacing = 10 };
    private readonly TextBlock _homeStatus;
    private readonly ScrollViewer _statsScroll;
    private readonly StackPanel _statsBody = new() { Spacing = 10 };
    private readonly ComparePanel _comparePanel;
    private readonly LogPanel _logPanel;
    private readonly ToolboxPage _toolboxPage;
    private readonly DecoderPanel _decoderPanel;
    private readonly ValuesPanel _valuesPanel;
    private readonly ApiPanel _apiPanel;
    private readonly McpPanel _mcpPanel;
    private readonly UpdatePanel _updatePanel;
    private readonly AiProviderPanel _aiPanel;
    private readonly WebHookPanel _webHookPanel;
    private readonly ForwarderPanel _forwarderPanel;
    private readonly KnowledgePanel? _knowledgePanel;
    private readonly AnalysisInsightPanel _analysisPanel;
    private readonly Dictionary<string, RuleShellPanel> _ruleShells = [];
    private readonly Dictionary<string, ComposerPanel> _composerPanels = [];
    private readonly Grid _unavailablePanel;
    private readonly TextBlock _unavailableReason;
    private readonly TextBlock _unavailableMeta;
    private readonly StackPanel _unavailableActions = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _loadingPanel;
    private readonly Grid _errorPanel;
    private readonly TextBlock _errorText;
    private Action? _errorRetry;
    private string _activeId = string.Empty;
    private string _navSignature = string.Empty;
    private PacketRowDto? _currentPacket;
    private PacketOrigin _origin;
    private PacketOrigin _pickerOrigin;
    private long _dockPacketId = -1;
    private bool _loaded;
    private bool _syncingPicker;
    private bool _switchingLayout;

    /// <summary>构造面板工作台页。</summary>
    /// <param name="shell">外壳视图模型（抓包 / 会话库 / 工具箱）。</param>
    /// <param name="host">宿主窗口（复制 / 保存 / 异常兜底）。</param>
    /// <param name="ui">界面服务（导航 / 文件选择 / 通知）。</param>
    /// <param name="vm">面板工作台视图模型（清单 / 门控 / 布局 / 日志）。</param>
    public PanelWorkbenchPage(ShellViewModel shell, MainWindow host, UiServices ui, PanelWorkbenchViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(vm);
        _shell = shell;
        _host = host;
        _ui = ui;
        _vm = vm;
        var palette = Ui.P;

        // 把工作区面板登记进 UI 面板服务：配置中心「工作区面板」分区可统一控制显隐（§26.3）
        foreach (var descriptor in _vm.Panels)
        {
            _ui.Panels.Register(WorkspacePanelCatalog.ToUiPanel(descriptor));
        }

        _dock = new DetailDock(
            host,
            (packetId, source, offset) => _origin == PacketOrigin.Library
                ? _shell.Library.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset)
                : _shell.Capture.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset),
            (packetId, source) => _origin == PacketOrigin.Library
                ? _shell.Library.LoadPacketNotesAsync(packetId, source)
                : _shell.Capture.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => _origin == PacketOrigin.Library
                ? _shell.Library.AddPacketNoteAsync(anchor, text)
                : _shell.Capture.AddPacketNoteAsync(anchor, text),
            note => _origin == PacketOrigin.Library
                ? _shell.Library.RemovePacketNoteAsync(note)
                : _shell.Capture.RemovePacketNoteAsync(note));
        _dock.SetChannel("面板工作台");
        _shell.Capture.NotesChanged += (_, change) =>
        {
            if (_origin == PacketOrigin.Capture)
            {
                _dock.RefreshNotes(change);
            }
        };
        _shell.Library.NotesChanged += (_, change) =>
        {
            if (_origin == PacketOrigin.Library)
            {
                _dock.RefreshNotes(change);
            }
        };

        // 左侧：分组 + 面板清单
        var left = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer
            {
                Content = _navStack,
                Padding = new Thickness(8, 10, 8, 10),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        // 右侧头部：面板标题 + 分组 + 可用性 + 元信息 + 刷新
        _title = Ui.Text("面板工作台", 15, palette.Text, FontWeight.SemiBold);
        _groupTag = Ui.Tag("检查", palette.TagSlateBg, palette.TagSlateFg, 9.5, 18, 3);
        _statusTag = Ui.Tag("可用", palette.OkBg, palette.OkFg, 9.5, 18, 3);
        _desc = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        var refresh = Ui.Clickable(
            Ui.Text("刷新", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(RefreshAsync),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(10, 3, 10, 3));
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"),
            ColumnSpacing = 8,
        };
        header.Children.Add(_title);
        Grid.SetColumn(_groupTag, 1);
        header.Children.Add(_groupTag);
        Grid.SetColumn(_statusTag, 2);
        header.Children.Add(_statusTag);
        Grid.SetColumn(_desc, 3);
        header.Children.Add(_desc);
        Grid.SetColumn(refresh, 4);
        header.Children.Add(refresh);

        // 详情 / 封包：左侧封包选择 + 右侧详情坞（协议树 / 字节视图）
        _pickerInfo = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        var pickerTable = Ui.TableList(
            BuildPickerColumns(),
            _pickerRows,
            packet => SelectPacket(packet),
            "暂无封包",
            "先在抓包工作台开始抓包，或在会话管理导入 / 打开会话。",
            26);
        var pickerGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        pickerGrid.Children.Add(_pickerInfo);
        Grid.SetRow(pickerTable, 1);
        pickerGrid.Children.Add(pickerTable);
        var pickerCard = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = pickerGrid,
        };
        // 封包选择列与详情坞按权重分配宽度（原固定 280px 在窄窗口下把详情坞挤到裁切）
        pickerCard.MinWidth = 160;
        _packetWorkspace = new Grid { ColumnDefinitions = new ColumnDefinitions("1.1*,3.2*"), ColumnSpacing = 10 };
        _packetWorkspace.Children.Add(pickerCard);
        Grid.SetColumn(_dock.Root, 1);
        _packetWorkspace.Children.Add(_dock.Root);

        // 主页
        _homeStatus = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        _homeScroll = new ScrollViewer
        {
            Content = _homeBody,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // 流量统计
        _statsScroll = new ScrollViewer
        {
            Content = _statsBody,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        _comparePanel = new ComparePanel(host, ui, () => _currentPacket, LoadPacketHexAsync);
        _logPanel = new LogPanel(vm, host, ui);
        _toolboxPage = new ToolboxPage(shell, host);
        _decoderPanel = new DecoderPanel(host, shell.Decoder);
        _valuesPanel = new ValuesPanel(host, ui, LoadCurrentPacketHexTextAsync);
        _apiPanel = new ApiPanel(host, ui, new ApiViewModel(vm.Api));
        _mcpPanel = new McpPanel(host, new McpViewModel(vm.Mcp));
        _updatePanel = new UpdatePanel(host, new UpdateViewModel(vm.Update, vm.HotSwap));
        _aiPanel = new AiProviderPanel(host, new AiProviderViewModel(vm.Ai));
        _webHookPanel = new WebHookPanel(host, new WebHookViewModel(vm.Automation));
        _forwarderPanel = new ForwarderPanel(host, new ForwarderViewModel(vm.Automation));
        _analysisPanel = new AnalysisInsightPanel(
            host,
            new AnalysisInsightPanelViewModel(vm.Analyze, vm.AiAssist, vm.Events),
            () => _currentPacket?.Id,
            () => _shell.Library.CurrentSessionId);
        _contentHost.Children.Add(_analysisPanel.Root);
        if (vm.Knowledge is { } knowledge)
        {
            _knowledgePanel = new KnowledgePanel(knowledge, () => _currentPacket?.Id);
            _contentHost.Children.Add(_knowledgePanel.Root);
        }

        // 不可用面板（empty / error 三态：原因 + 下一步动作 + 重试）
        _unavailableReason = new TextBlock
        {
            FontSize = 11.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _unavailableMeta = new TextBlock
        {
            FontSize = 10,
            Foreground = palette.Muted,
            FontFamily = Ui.MonoFont,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var unavailableIcon = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(21),
            Background = palette.SurfaceAlt,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Viewbox { Width = 22, Height = 22, Child = Ui.Icon("cube", 22, palette.Muted) },
        };
        var unavailableStack = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        unavailableStack.Children.Add(unavailableIcon);
        unavailableStack.Children.Add(Ui.Text("面板暂不可用", 13, palette.Text, FontWeight.SemiBold));
        unavailableStack.Children.Add(_unavailableReason);
        unavailableStack.Children.Add(_unavailableMeta);
        unavailableStack.Children.Add(_unavailableActions);
        _unavailablePanel = new Grid { Children = { unavailableStack } };

        // 加载中（三态之一）
        var loadingStack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        loadingStack.Children.Add(Ui.Icon("clock", 18, palette.Muted));
        loadingStack.Children.Add(Ui.Text("正在加载面板…", 12, palette.Muted));
        _loadingPanel = new Grid { Background = palette.Bg, Children = { loadingStack } };

        // 错误（三态之一：原因 + 重试）
        _errorText = new TextBlock
        {
            FontSize = 11,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 460,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var retry = Ui.Clickable(
            Ui.Text("重试", 10.5, palette.AccentText),
            () => _errorRetry?.Invoke(),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(12, 4, 12, 4));
        var errorStack = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        errorStack.Children.Add(Ui.Text("面板加载失败", 13, palette.Text, FontWeight.SemiBold));
        errorStack.Children.Add(_errorText);
        errorStack.Children.Add(retry);
        _errorPanel = new Grid { Background = palette.Bg, Children = { errorStack } };

        _contentHost.Children.Add(_packetWorkspace);
        _contentHost.Children.Add(_homeScroll);
        _contentHost.Children.Add(_statsScroll);
        _contentHost.Children.Add(_comparePanel.Root);
        _contentHost.Children.Add(_logPanel.Root);
        _contentHost.Children.Add(_toolboxPage.Root);
        _contentHost.Children.Add(_decoderPanel.Root);
        _contentHost.Children.Add(_valuesPanel.Root);
        _contentHost.Children.Add(_apiPanel.Root);
        _contentHost.Children.Add(_mcpPanel.Root);
        _contentHost.Children.Add(_updatePanel.Root);
        _contentHost.Children.Add(_aiPanel.Root);
        _contentHost.Children.Add(_webHookPanel.Root);
        _contentHost.Children.Add(_forwarderPanel.Root);
        _contentHost.Children.Add(_unavailablePanel);
        _contentHost.Children.Add(_errorPanel);
        _contentHost.Children.Add(_loadingPanel);
        foreach (var child in _contentHost.Children)
        {
            child.IsVisible = false;
        }

        var right = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };
        right.Children.Add(header);
        Grid.SetRow(_contentHost, 1);
        right.Children.Add(_contentHost);

        // 左侧分组导航与右侧内容区按权重分配（原固定 228px 在窄窗口下挤占内容区）
        left.MinWidth = 150;
        left.MaxWidth = 240;
        var rootGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1*,4.2*"),
            Background = palette.Bg,
        };
        rootGrid.Children.Add(left);
        Grid.SetColumn(right, 1);
        rootGrid.Children.Add(right);
        Root = rootGrid;

        _vm.Layout.Changed += (_, _) => OnLayoutChanged();
        _shell.Capture.PropertyChanged += OnCaptureChanged;
        _shell.Library.PropertyChanged += OnLibraryChanged;
        _shell.Library.PacketRows.CollectionChanged += OnLibraryPacketsChanged;
        _shell.Library.SessionItems.CollectionChanged += OnSessionsChanged;

        BuildNav();
        if (ResolveActivePanel() is { } initial)
        {
            _activeId = initial.Id;
            ShowPanel(initial, _vm.Resolve(initial.Id, _currentPacket is not null));
        }
        else
        {
            ShowOnly(_loadingPanel);
        }
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>请求打开指定面板（功能坞「在面板工作台中打开」/ 命令面板共用）：记录激活面板并切到面板工作台页。</summary>
    /// <param name="id">面板 id。</param>
    public void RequestOpen(string id)
    {
        if (_vm.Find(id) is null)
        {
            return;
        }

        _activeId = id;
        _vm.ActivePanelId = id;
        _shell.Navigate(ShellPage.Panels);
    }

    /// <summary>页面切到前台时调用（由主窗口页面切换触发）：首次加载会话库后展示当前面板。</summary>
    public void OnShown()
    {
        if (!_loaded)
        {
            _ = _host.RunSafeAsync(EnsureLoadedAsync);
            return;
        }

        RefreshPicker();
        if (ResolveActivePanel() is not { } panel)
        {
            ShowAllHidden();
            return;
        }

        if (string.Equals(panel.Id, _activeId, StringComparison.Ordinal))
        {
            ApplyNavStyles();
            ShowPanel(panel, _vm.Resolve(panel.Id, _currentPacket is not null));
        }
        else
        {
            ActivatePanel(panel.Id);
        }
    }

    /// <summary>刷新当前面板（F5 / 头部刷新按钮）：重读会话库后重建内容。</summary>
    public async Task RefreshAsync()
    {
        ShowOnly(_loadingPanel);
        try
        {
            await _shell.Library.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowError($"刷新失败：{ex.Message}", () => _ = _host.RunSafeAsync(RefreshAsync));
            return;
        }

        _loaded = true;
        RefreshPicker();
        if (ResolveActivePanel() is not { } panel)
        {
            ShowAllHidden();
            return;
        }

        if (string.Equals(panel.Id, _activeId, StringComparison.Ordinal))
        {
            ShowPanel(panel, _vm.Resolve(panel.Id, _currentPacket is not null));
        }
        else
        {
            ActivatePanel(panel.Id);
        }
    }

    private async Task EnsureLoadedAsync()
    {
        ShowOnly(_loadingPanel);
        try
        {
            await _shell.Library.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _loaded = true;
            ShowError($"加载会话失败：{ex.Message}", () => _ = _host.RunSafeAsync(EnsureLoadedAsync));
            return;
        }

        _loaded = true;
        OnShown();
    }

    private Task<PacketHexDto?> LoadPacketHexAsync(PacketRowDto packet) => _origin == PacketOrigin.Library
        ? _shell.Library.LoadPacketHexAsync(packet.Id)
        : _shell.Capture.LoadPacketHexAsync(packet.Id);

    /// <summary>取值器 / 比对等面板取「当前封包」的字节：优先面板内选择，其次实时抓包当前包，最后会话库当前包。</summary>
    private async Task<string?> LoadCurrentPacketHexTextAsync()
    {
        if (_currentPacket is null && _shell.Capture.SelectedPacket is { } live)
        {
            _currentPacket = live;
            _origin = PacketOrigin.Capture;
        }

        if (_currentPacket is null
            && _shell.Library.CurrentPacketId is { } libraryPacketId
            && _shell.Library.PacketRows.FirstOrDefault(packet => packet.Id == libraryPacketId) is { } libraryPacket)
        {
            _currentPacket = libraryPacket;
            _origin = PacketOrigin.Library;
        }

        if (_currentPacket is not { } packet)
        {
            return null;
        }

        var hex = await LoadPacketHexAsync(packet).ConfigureAwait(true);
        return hex is { Unavailable: false, Hex.Length: > 0 } ? hex.Hex : null;
    }

    private void OnLayoutChanged()
    {
        if (_switchingLayout)
        {
            return;
        }

        var signature = BuildNavSignature();
        if (!string.Equals(signature, _navSignature, StringComparison.Ordinal))
        {
            BuildNav();
            if (ResolveActivePanel() is { } panel && !string.Equals(panel.Id, _activeId, StringComparison.Ordinal))
            {
                ActivatePanel(panel.Id);
            }

            return;
        }

        ApplyNavStyles();
    }

    private string BuildNavSignature()
    {
        var parts = new List<string>();
        foreach (var group in Enum.GetValues<WorkspacePanelGroup>())
        {
            parts.Add($"{group}:{(_vm.IsGroupCollapsed(group) ? "1" : "0")}");
        }

        foreach (var panel in _vm.Panels)
        {
            if (_vm.IsPanelVisible(panel.Id))
            {
                parts.Add(panel.Id);
            }
        }

        return string.Join('|', parts);
    }

    private void BuildNav()
    {
        _navStack.Children.Clear();
        _navRows.Clear();
        var palette = Ui.P;
        foreach (var group in Enum.GetValues<WorkspacePanelGroup>())
        {
            var panels = _vm.Panels.Where(panel => panel.Group == group).ToList();
            if (panels.Count == 0)
            {
                continue;
            }

            var visible = panels.Where(panel => _vm.IsPanelVisible(panel.Id)).ToList();
            var collapsed = _vm.IsGroupCollapsed(group);
            var headerContent = Ui.HStack(4);
            headerContent.Children.Add(Ui.Text(collapsed ? "▸" : "▾", 10, palette.Muted));
            headerContent.Children.Add(Ui.Text(
                $"{WorkspacePanelCatalog.GroupLabel(group)} · {visible.Count}/{panels.Count}",
                10.5,
                palette.Muted,
                FontWeight.SemiBold));
            var headerRow = Ui.Clickable(
                headerContent,
                () =>
                {
                    if (!_vm.SetGroupCollapsed(group, !_vm.IsGroupCollapsed(group)))
                    {
                        BuildNav();
                    }
                },
                padding: new Thickness(6, 5, 6, 5),
                radius: 4);
            headerRow.Margin = new Thickness(0, 4, 0, 1);
            _navStack.Children.Add(headerRow);
            if (collapsed)
            {
                continue;
            }

            foreach (var panel in visible)
            {
                _navStack.Children.Add(BuildPanelRow(panel));
            }

            if (visible.Count == 0)
            {
                var hint = Ui.Text("（该分组面板已全部隐藏，可在配置中心恢复）", 9.5, palette.Muted, ellipsis: true);
                hint.Margin = new Thickness(10, 2, 6, 4);
                _navStack.Children.Add(hint);
            }
        }

        _navSignature = BuildNavSignature();
        ApplyNavStyles();
    }

    private Border BuildPanelRow(WorkspacePanelDescriptor panel)
    {
        var palette = Ui.P;
        var availability = _vm.Resolve(panel.Id, _currentPacket is not null);
        var indicator = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Background = palette.Accent,
            Margin = new Thickness(0, 5, 0, 5),
            IsVisible = false,
        };
        var icon = Ui.Icon(panel.IconKey, 13, palette.Text);
        icon.Opacity = 0.82;
        icon.Margin = new Thickness(4, 0, 4, 0);
        var label = Ui.Text(panel.Title, 11.5, palette.Text, ellipsis: true);
        var status = Ui.Text(AvailabilityShort(availability), 9.5, palette.Muted, ellipsis: true);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,Auto,*,Auto"), ColumnSpacing = 2 };
        grid.Children.Add(indicator);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        Grid.SetColumn(label, 2);
        grid.Children.Add(label);
        Grid.SetColumn(status, 3);
        grid.Children.Add(status);
        var row = new Border
        {
            Child = grid,
            Background = palette.Transparent,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(2, 3, 6, 3),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.PointerEntered += (_, _) =>
        {
            if (!string.Equals(panel.Id, _activeId, StringComparison.Ordinal))
            {
                row.Background = palette.Hover;
            }
        };
        row.PointerExited += (_, _) =>
        {
            row.Background = string.Equals(panel.Id, _activeId, StringComparison.Ordinal) ? palette.Selected : palette.Transparent;
        };
        row.PointerPressed += (_, e) =>
        {
            if (!e.Handled && e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                ActivatePanel(panel.Id);
                e.Handled = true;
            }
        };
        _navRows[panel.Id] = (row, indicator, label);
        return row;
    }

    private void ApplyNavStyles()
    {
        var palette = Ui.P;
        foreach (var (id, entry) in _navRows)
        {
            var on = string.Equals(id, _activeId, StringComparison.Ordinal);
            entry.Row.Background = on ? palette.Selected : palette.Transparent;
            entry.Indicator.IsVisible = on;
            entry.Label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    private WorkspacePanelDescriptor? ResolveActivePanel()
    {
        var visible = _vm.Panels.Where(panel => _vm.IsPanelVisible(panel.Id)).ToList();
        if (visible.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(_activeId) && visible.FirstOrDefault(panel => panel.Id == _activeId) is { } current)
        {
            return current;
        }

        if (!string.IsNullOrEmpty(_vm.ActivePanelId) && visible.FirstOrDefault(panel => panel.Id == _vm.ActivePanelId) is { } remembered)
        {
            return remembered;
        }

        return visible[0];
    }

    private void ActivatePanel(string id)
    {
        var panel = _vm.Find(id);
        if (panel is null || !_vm.IsPanelVisible(id))
        {
            return;
        }

        var availability = _vm.Resolve(id, _currentPacket is not null);
        _activeId = id;
        _switchingLayout = true;
        try
        {
            _vm.ActivePanelId = id;
        }
        finally
        {
            _switchingLayout = false;
        }

        _vm.ReportPanelSwitched(panel, availability);
        if (availability != WorkspacePanelAvailability.Available)
        {
            _vm.ReportPanelUnavailable(panel, availability);
        }

        ApplyNavStyles();
        ShowPanel(panel, availability);
    }

    private void ShowPanel(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        var palette = Ui.P;
        _title.Text = panel.Title;
        _groupTag.Child = Ui.Text(WorkspacePanelCatalog.GroupLabel(panel.Group), 9.5, palette.TagSlateFg, FontWeight.SemiBold);
        SetStatusTag(availability);
        _desc.Text = DescribePanel(panel, availability);

        if (panel.Id is "detail" or "packet")
        {
            ShowPacketWorkspace(panel);
            return;
        }

        // 规则类面板（拦截 / 修改 / 回复 / 重定向）：规则读写真实规则存储，可在当前会话上试跑累计命中
        if (RuleShellSpec.For(panel.Id) is { } spec)
        {
            if (_vm.Rules is not { } rules)
            {
                ShowUnavailable(panel, WorkspacePanelAvailability.RequiresCapability);
                return;
            }

            if (!_ruleShells.TryGetValue(panel.Id, out var shell))
            {
                var query = _vm.Query;
                shell = new RuleShellPanel(
                    spec,
                    panel.Id,
                    rules,
                    () => _shell.Library.CurrentSessionId,
                    (sessionId, ct) => LoadRuleExchangesAsync(query, sessionId, ct),
                    () => ActivatePanel(panel.Id));
                _ruleShells[panel.Id] = shell;
                _contentHost.Children.Add(shell.Root);
            }

            shell.SetReason(PanelWorkbenchViewModel.DescribeUnavailable(panel, availability));
            ShowOnly(shell.Root);
            return;
        }

        if (availability == WorkspacePanelAvailability.Available)
        {
            switch (panel.Id)
            {
                case "home":
                    RefreshHome();
                    ShowOnly(_homeScroll);
                    return;
                case "stats":
                    RefreshStats();
                    ShowOnly(_statsScroll);
                    return;
                case "compare":
                    _comparePanel.Activate();
                    ShowOnly(_comparePanel.Root);
                    return;
                case "log":
                    _logPanel.Activate();
                    ShowOnly(_logPanel.Root);
                    return;
                case "toolbox":
                    ShowOnly(_toolboxPage.Root);
                    return;
                case "decoder":
                    _decoderPanel.Activate();
                    ShowOnly(_decoderPanel.Root);
                    return;
                case "values":
                    ShowOnly(_valuesPanel.Root);
                    return;
                case "composer":
                case "http-composer":
                    ShowOnly(ComposerShell(panel.Id).Root);
                    return;
                case "api":
                    _apiPanel.Activate();
                    ShowOnly(_apiPanel.Root);
                    return;
                case "mcp":
                    _mcpPanel.Activate();
                    ShowOnly(_mcpPanel.Root);
                    return;
                case "update":
                    _updatePanel.Activate();
                    ShowOnly(_updatePanel.Root);
                    return;
                case "ai":
                    _aiPanel.Activate();
                    ShowOnly(_aiPanel.Root);
                    return;
                case "webhook":
                    _webHookPanel.Activate();
                    ShowOnly(_webHookPanel.Root);
                    return;
                case "forwarder":
                    _forwarderPanel.Activate();
                    ShowOnly(_forwarderPanel.Root);
                    return;
                case "knowledge":
                    if (_knowledgePanel is null)
                    {
                        ShowUnavailable(panel, WorkspacePanelAvailability.RequiresCapability);
                        return;
                    }

                    ShowOnly(_knowledgePanel.Root);
                    return;
                case "analysis":
                    ShowOnly(_analysisPanel.Root);
                    return;
            }
        }

        ShowUnavailable(panel, availability);
    }

    /// <summary>取（或惰性创建）发送器面板：同一面板复用实例，保留最后一次已填内容。</summary>
    /// <param name="panelId">面板 Id（composer / http-composer）。</param>
    private ComposerPanel ComposerShell(string panelId)
    {
        if (_composerPanels.TryGetValue(panelId, out var existing))
        {
            return existing;
        }

        var panel = new ComposerPanel(_host, _ui, ComposerSpec.For(panelId)!, _vm.Composer, _vm.Replay, _vm.Schemes);
        _composerPanels[panelId] = panel;
        _contentHost.Children.Add(panel.Root);
        return panel;
    }

    /// <summary>规则试跑用的事务加载：把当前会话的 HTTP 事务（最多 500 条）读成内存列表。</summary>
    /// <param name="query">会话查询服务（未装配时返回空列表）。</param>
    /// <param name="sessionId">会话 Id。</param>
    /// <param name="ct">取消令牌。</param>
    private static async Task<IReadOnlyList<Exchange>> LoadRuleExchangesAsync(TrafficQueryService? query, long sessionId, CancellationToken ct)
    {
        if (query is null)
        {
            return [];
        }

        var exchanges = new List<Exchange>();
        await foreach (var exchange in query.QueryExchangesAsync(new ExchangeQuery(sessionId, MaxLimit: 500), ct).ConfigureAwait(false))
        {
            exchanges.Add(exchange);
        }

        return exchanges;
    }

    private void SetStatusTag(WorkspacePanelAvailability availability)
    {
        var palette = Ui.P;
        var (bg, fg) = availability switch
        {
            WorkspacePanelAvailability.Available => (palette.OkBg, palette.OkFg),
            WorkspacePanelAvailability.RequiresSelection => (palette.InfBg, palette.InfFg),
            WorkspacePanelAvailability.Hidden => (palette.UnkBg, palette.UnkFg),
            _ => (palette.LateBg, palette.LateFg),
        };
        _statusTag.Background = bg;
        _statusTag.Child = Ui.Text(PanelWorkbenchViewModel.AvailabilityLabel(availability), 9.5, fg, FontWeight.SemiBold);
    }

    private static string DescribePanel(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        var scope = panel.RequiredCapability is { Length: > 0 } capability
            ? $"能力 {capability}"
            : panel.ModuleId is { Length: > 0 } module
                ? $"模块 {module}"
                : "内核 / UI 自带";
        return $"{panel.Id} · {scope} · {PanelWorkbenchViewModel.AvailabilityLabel(availability)}";
    }

    private void ShowPacketWorkspace(WorkspacePanelDescriptor panel)
    {
        RefreshPicker();
        ShowOnly(_packetWorkspace);
        if (_currentPacket is { } packet)
        {
            if (_dockPacketId != packet.Id)
            {
                _dockPacketId = packet.Id;
                _dock.ShowPacket(packet);
                LoadDockDetail(packet);
            }

            ApplyDockMode();
            return;
        }

        _dockPacketId = -1;
        _dock.ShowEmpty();
        ApplyDockMode();
    }

    /// <summary>读取当前包的协议树并写入详情坞（按包 ID 读，切包 / 换面板后到达的旧结果丢弃）。</summary>
    private void LoadDockDetail(PacketRowDto packet)
    {
        _ = _host.RunSafeAsync(async () =>
        {
            await _shell.Library.InspectPacketAsync(packet.Id).ConfigureAwait(true);
            if (!ReferenceEquals(_dock.Current, packet))
            {
                return;
            }

            _dock.SetDetail(_shell.Library.StatusText.StartsWith("失败", StringComparison.Ordinal)
                ? _shell.Library.StatusText
                : _shell.Library.DetailText);
        });
    }

    private void ApplyDockMode()
    {
        if (_activeId == "packet")
        {
            _dock.ShowHex();
        }
        else
        {
            _dock.ShowTree();
        }
    }

    private void SelectPacket(PacketRowDto packet)
    {
        if (_syncingPicker)
        {
            return;
        }

        _currentPacket = packet;
        _origin = _pickerOrigin;
        _dockPacketId = -1;
        var panel = _vm.Find(_activeId);
        if (panel is not null && panel.Id is "detail" or "packet")
        {
            BuildNav();
            ShowPanel(panel, _vm.Resolve(panel.Id, _currentPacket is not null));
        }
    }

    private void RefreshPicker()
    {
        if (_syncingPicker)
        {
            return;
        }

        _syncingPicker = true;
        try
        {
            // 跟随外部选择（抓包页 / 会话库当前包）
            if (_shell.Capture.SelectedPacket is { } live && (_currentPacket is null || _currentPacket.Id != live.Id))
            {
                _currentPacket = live;
                _origin = PacketOrigin.Capture;
                _dockPacketId = -1;
            }
            else if (_currentPacket is null && _shell.Library.CurrentPacketId is { } libraryPacketId)
            {
                var found = _shell.Library.PacketRows.FirstOrDefault(packet => packet.Id == libraryPacketId);
                if (found is not null)
                {
                    _currentPacket = found;
                    _origin = PacketOrigin.Library;
                    _dockPacketId = -1;
                }
            }

            var source = _shell.Capture.Packets.Count > 0
                ? PacketOrigin.Capture
                : _shell.Library.PacketRows.Count > 0
                    ? PacketOrigin.Library
                    : _origin;
            var items = source == PacketOrigin.Library
                ? _shell.Library.PacketRows
                : _shell.Capture.Packets;
            if (_currentPacket is not null && items.All(packet => packet.Id != _currentPacket.Id))
            {
                _currentPacket = null;
                _origin = PacketOrigin.None;
                _dockPacketId = -1;
            }

            if (_currentPacket is not null && _origin == PacketOrigin.None)
            {
                _origin = source;
            }

            _pickerOrigin = source;
            var total = items.Count;
            var start = Math.Max(0, total - PickerLimit);
            _pickerRows.Clear();
            for (var i = start; i < total; i++)
            {
                _pickerRows.Add(items[i]);
            }

            var label = source == PacketOrigin.Library ? "会话库" : "实时抓包";
            _pickerInfo.Text = _currentPacket is { } current
                ? $"当前 #{current.Sequence.ToString(CultureInfo.InvariantCulture)} · {label} {total.ToString(CultureInfo.InvariantCulture)} 包（显示最近 {_pickerRows.Count.ToString(CultureInfo.InvariantCulture)}）"
                : $"{label} {total.ToString(CultureInfo.InvariantCulture)} 包（显示最近 {_pickerRows.Count.ToString(CultureInfo.InvariantCulture)}）· 选择一条包";
        }
        finally
        {
            _syncingPicker = false;
        }
    }

    private void ShowUnavailable(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        _unavailableReason.Text = PanelWorkbenchViewModel.DescribeUnavailable(panel, availability);
        var requirement = panel.RequiredCapability is { Length: > 0 } capability
            ? $" · 需要能力 {capability}"
            : panel.ModuleId is { Length: > 0 } module
                ? $" · 需要模块 {module}"
                : string.Empty;
        _unavailableMeta.Text = $"面板 {panel.Id} · 分组 {WorkspacePanelCatalog.GroupLabel(panel.Group)}{requirement}";
        _unavailableActions.Children.Clear();
        if (availability == WorkspacePanelAvailability.RequiresSelection)
        {
            _unavailableActions.Children.Add(ActionButton("前往抓包工作台", () => _ui.Navigation.Navigate(ShellPage.Nic)));
            _unavailableActions.Children.Add(ActionButton("打开会话管理", () => _ui.Navigation.Navigate(ShellPage.Sessions)));
        }
        else
        {
            _unavailableActions.Children.Add(ActionButton("前往协议工具箱", () => _ui.Navigation.Navigate(ShellPage.Toolbox)));
            _unavailableActions.Children.Add(ActionButton("打开配置中心", () => _ui.Navigation.Navigate(ShellPage.Config)));
        }

        _unavailableActions.Children.Add(ActionButton("重试", () => ActivatePanel(panel.Id)));
        ShowOnly(_unavailablePanel);
    }

    private void ShowAllHidden()
    {
        _unavailableReason.Text = "全部分组面板都已隐藏：请到配置中心「工作台面板」重新勾选要显示的面板。";
        _unavailableMeta.Text = "工作区面板";
        _unavailableActions.Children.Clear();
        _unavailableActions.Children.Add(ActionButton("打开配置中心", () => _ui.Navigation.Navigate(ShellPage.Config)));
        _title.Text = "面板工作台";
        _desc.Text = "无可见面板";
        ShowOnly(_unavailablePanel);
    }

    private void ShowError(string message, Action retry)
    {
        _errorText.Text = message;
        _errorRetry = retry;
        ShowOnly(_errorPanel);
    }

    private void ShowOnly(Control control)
    {
        foreach (var child in _contentHost.Children)
        {
            if (child is Control candidate)
            {
                candidate.IsVisible = ReferenceEquals(candidate, control);
            }
        }
    }

    private void RefreshHome()
    {
        var palette = Ui.P;
        _homeBody.Children.Clear();

        var intro = Ui.VStack(6);
        var titleRow = Ui.HStack(8);
        titleRow.Children.Add(Ui.Icon("apps", 16, palette.Text));
        titleRow.Children.Add(Ui.Text("欢迎使用 NetLens 面板工作台", 14, palette.Text, FontWeight.SemiBold));
        intro.Children.Add(titleRow);
        intro.Children.Add(Ui.Text(
            "左侧按 7 组列出全部面板：可用面板直接打开，未启用的面板会说明所需能力与下一步；激活面板、分组折叠与显隐都会记入布局（config/workspace.json）。",
            11,
            palette.Muted));
        var actions = Ui.HStack(6);
        actions.Children.Add(Ui.Clickable(
            Ui.Text("开始抓包", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ui.Navigation.Navigate(ShellPage.Nic),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        actions.Children.Add(ActionButton("导入抓包文件", () => _ui.Navigation.Navigate(ShellPage.Sessions)));
        actions.Children.Add(ActionButton("会话管理", () => _ui.Navigation.Navigate(ShellPage.Sessions)));
        actions.Children.Add(ActionButton("协议工具箱", () => _ui.Navigation.Navigate(ShellPage.Toolbox)));
        actions.Children.Add(ActionButton("配置中心", () => _ui.Navigation.Navigate(ShellPage.Config)));
        intro.Children.Add(actions);
        if (!string.IsNullOrEmpty(_homeStatus.Text))
        {
            intro.Children.Add(_homeStatus);
        }

        _homeBody.Children.Add(Ui.Card(intro));

        var recent = Ui.VStack(6);
        recent.Children.Add(Ui.Text("近期会话", 11, palette.Muted, FontWeight.SemiBold));
        var sessions = _shell.Library.SessionItems.OrderByDescending(session => session.StartedAt).Take(8).ToList();
        if (sessions.Count == 0)
        {
            recent.Children.Add(Ui.Empty("暂无会话", "导入 pcap / pcapng 文件，或到抓包工作台开始实时抓包；导入后会话会出现在这里。"));
        }
        else
        {
            foreach (var session in sessions)
            {
                recent.Children.Add(BuildSessionRow(session));
            }
        }

        _homeBody.Children.Add(Ui.Card(recent));

        var keys = Ui.VStack(4);
        keys.Children.Add(Ui.Text("快捷键", 11, palette.Muted, FontWeight.SemiBold));
        foreach (var (gesture, text) in Shortcuts)
        {
            var row = Ui.HStack(8);
            row.Children.Add(Ui.Text(gesture, 10.5, palette.AccentText, FontWeight.SemiBold, mono: true));
            row.Children.Add(Ui.Text(text, 11, palette.Text));
            keys.Children.Add(row);
        }

        _homeBody.Children.Add(Ui.Card(keys));
    }

    private Border BuildSessionRow(SessionDto session)
    {
        var palette = Ui.P;
        var row = Ui.HStack(8);
        row.Children.Add(Ui.Text($"#{session.Id.ToString(CultureInfo.InvariantCulture)}", 10, palette.AccentText, mono: true));
        row.Children.Add(Ui.Text(session.Name, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true));
        row.Children.Add(Ui.Text(
            $"{session.PacketCount.ToString(CultureInfo.InvariantCulture)} 包 · {FormatBytes(session.ByteCount)}",
            10,
            palette.Muted,
            mono: true));
        row.Children.Add(Ui.Text(
            session.StartedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
            10,
            palette.Muted,
            mono: true));
        return Ui.Clickable(
            row,
            () => _ = _host.RunSafeAsync(() => OpenSessionAsync(session)),
            padding: new Thickness(6, 4, 6, 4),
            radius: 4);
    }

    private async Task OpenSessionAsync(SessionDto session)
    {
        await _shell.Library.OpenSessionAsync(session.Id).ConfigureAwait(true);
        if (_shell.Library.StatusText.StartsWith("失败", StringComparison.Ordinal))
        {
            _homeStatus.Text = _shell.Library.StatusText;
            _homeStatus.Foreground = Ui.P.BadFg;
            RefreshHome();
            return;
        }

        _homeStatus.Text = string.Empty;
        _ui.Navigation.Navigate(ShellPage.Sessions);
    }

    private void RefreshStats()
    {
        var palette = Ui.P;
        _statsBody.Children.Clear();
        var useLibrary = _shell.Capture.Packets.Count == 0 && _shell.Library.PacketRows.Count > 0;
        var packets = useLibrary
            ? (IEnumerable<PacketRowDto>)_shell.Library.PacketRows
            : _shell.Capture.Packets;
        var summary = _stats.Record(packets);
        var sourceLabel = useLibrary ? "会话库" : "实时抓包";

        var head = Ui.HStack(6);
        head.Children.Add(Ui.Icon("diag", 13, palette.Text));
        head.Children.Add(Ui.Text(
            $"流量统计 · {sourceLabel}（{summary.Packets.ToString(CultureInfo.InvariantCulture)} 包）",
            12,
            palette.Text,
            FontWeight.SemiBold));
        head.Children.Add(ActionButton("刷新统计", RefreshStats));
        _statsBody.Children.Add(head);

        if (summary.Packets == 0)
        {
            _statsBody.Children.Add(Ui.Card(Ui.Empty(
                "暂无流量数据",
                "开始抓包或在会话管理打开一个会话后，这里会按协议与流汇总包数和字节数。")));
            return;
        }

        var metrics = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*"), ColumnSpacing = 8 };
        AddMetric(metrics, 0, "包总数", summary.Packets.ToString(CultureInfo.InvariantCulture), palette.Text);
        AddMetric(metrics, 1, "捕获字节", FormatBytes(summary.Bytes), palette.Text);
        AddMetric(
            metrics,
            2,
            "发送 / 接收",
            $"{summary.Outbound.ToString(CultureInfo.InvariantCulture)} / {summary.Inbound.ToString(CultureInfo.InvariantCulture)}",
            palette.Text);
        AddMetric(
            metrics,
            3,
            "拦截 / 改写",
            $"{summary.Blocked.ToString(CultureInfo.InvariantCulture)} / {summary.Modified.ToString(CultureInfo.InvariantCulture)}",
            summary.Blocked > 0 ? palette.BadFg : palette.Text);
        AddMetric(
            metrics,
            4,
            "专家提示",
            summary.ExpertTotal.ToString(CultureInfo.InvariantCulture),
            summary.ExpertTotal > 0 ? palette.InfFg : palette.Text);
        _statsBody.Children.Add(metrics);

        _statsBody.Children.Add(BuildStatTable(
            "按协议",
            ["协议", "包数", "字节", "占比"],
            summary.ByProtocol.Take(12).Select(stat => new[]
            {
                stat.Name,
                stat.Packets.ToString(CultureInfo.InvariantCulture),
                stat.Bytes.ToString(CultureInfo.InvariantCulture),
                Percent(stat.Bytes, summary.Bytes),
            }).ToList()));
        _statsBody.Children.Add(BuildStatTable(
            "按流",
            ["流", "包数", "字节", "占比"],
            summary.ByFlow.Take(10).Select(stat => new[]
            {
                stat.Flow,
                stat.Packets.ToString(CultureInfo.InvariantCulture),
                stat.Bytes.ToString(CultureInfo.InvariantCulture),
                Percent(stat.Bytes, summary.Bytes),
            }).ToList()));
    }

    private static void AddMetric(Grid grid, int column, string title, string value, IBrush valueBrush)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(3);
        stack.Children.Add(Ui.Text(title, 10, palette.Muted));
        stack.Children.Add(Ui.Text(value, 15, valueBrush, FontWeight.SemiBold, mono: true));
        var card = Ui.Card(stack, padding: new Thickness(10, 8, 10, 8));
        Grid.SetColumn(card, column);
        grid.Children.Add(card);
    }

    private static Border BuildStatTable(string title, IReadOnlyList<string> headers, List<string[]> rows)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(4);
        stack.Children.Add(Ui.Text(title, 11, palette.Muted, FontWeight.SemiBold));
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
            ColumnSpacing = 12,
            RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows.Count + 1))),
        };
        for (var column = 0; column < headers.Count; column++)
        {
            var cell = Ui.Text(headers[column], 10, palette.Muted, FontWeight.SemiBold);
            if (column > 0)
            {
                cell.HorizontalAlignment = HorizontalAlignment.Right;
            }

            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            for (var column = 0; column < row.Length && column < headers.Count; column++)
            {
                var cell = Ui.Text(row[column], 10.5, column == 0 ? palette.Text : palette.Muted, mono: column > 0, ellipsis: true);
                if (column > 0)
                {
                    cell.HorizontalAlignment = HorizontalAlignment.Right;
                }

                Grid.SetRow(cell, rowIndex + 1);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }

        stack.Children.Add(grid);
        return Ui.Card(stack, padding: new Thickness(10, 8, 10, 10));
    }

    private static string Percent(long part, long total) =>
        total <= 0 ? "—" : $"{(part * 100.0 / total).ToString("0.0", CultureInfo.InvariantCulture)}%";

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes.ToString(CultureInfo.InvariantCulture)} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{(bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture)} KB";
        }

        return bytes < 1024L * 1024 * 1024
            ? $"{(bytes / (1024.0 * 1024)).ToString("0.00", CultureInfo.InvariantCulture)} MB"
            : $"{(bytes / (1024.0 * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture)} GB";
    }

    private static string AvailabilityShort(WorkspacePanelAvailability availability) => availability switch
    {
        WorkspacePanelAvailability.Available => string.Empty,
        WorkspacePanelAvailability.RequiresSelection => "需选中",
        WorkspacePanelAvailability.RequiresCapability => "未启用",
        WorkspacePanelAvailability.RequiresModule => "缺模块",
        _ => "隐藏",
    };

    private static Border ActionButton(string text, Action onClick) =>
        Ui.Clickable(Ui.Text(text, 10.5, Ui.P.Muted), onClick, border: Ui.P.Border, radius: 999, padding: new Thickness(10, 3, 10, 3));

    private static IReadOnlyList<UiColumn<PacketRowDto>> BuildPickerColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<PacketRowDto>(
                "#",
                new GridLength(48),
                packet => Ui.Text(packet.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true, ellipsis: true),
                Right: true),
            new UiColumn<PacketRowDto>(
                "协议",
                new GridLength(1, GridUnitType.Star),
                packet => Ui.Text(TrafficAnalysis.ProtoLabel(packet), 10.5, palette.Text, ellipsis: true)),
            new UiColumn<PacketRowDto>(
                "方向",
                new GridLength(40),
                packet => Ui.Text(packet.Direction switch
                {
                    PacketDirection.Outbound => "发送",
                    PacketDirection.Inbound => "接收",
                    _ => "—",
                }, 10, palette.Muted, ellipsis: true)),
            new UiColumn<PacketRowDto>(
                "字节",
                new GridLength(52),
                packet => Ui.Text(packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true, ellipsis: true),
                Right: true),
        ];
    }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Root.IsVisible || e.PropertyName is not (
            nameof(CaptureViewModel.StatisticsText) or
            nameof(CaptureViewModel.SelectedPacket) or
            nameof(CaptureViewModel.SessionId) or
            nameof(CaptureViewModel.StatusText)))
        {
            return;
        }

        if (_activeId == "stats")
        {
            RefreshStats();
        }

        if (_activeId is "detail" or "packet")
        {
            RefreshSelectionFromExternal();
        }
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Root.IsVisible)
        {
            return;
        }

        if (_activeId == "home" && e.PropertyName is (
            nameof(MainViewModel.StatusText) or
            nameof(MainViewModel.SelectedSession) or
            nameof(MainViewModel.CurrentSessionId)))
        {
            RefreshHome();
        }

        if (_activeId == "stats" && e.PropertyName is (nameof(MainViewModel.StatusText) or nameof(MainViewModel.CurrentSessionId)))
        {
            RefreshStats();
        }

        if (_activeId is "detail" or "packet" && e.PropertyName is (nameof(MainViewModel.CurrentPacketId) or nameof(MainViewModel.CurrentSessionId)))
        {
            RefreshSelectionFromExternal();
        }
    }

    private void OnLibraryPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!Root.IsVisible)
        {
            return;
        }

        if (_activeId == "stats")
        {
            RefreshStats();
        }

        if (_activeId is "detail" or "packet")
        {
            RefreshSelectionFromExternal();
        }
    }

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (Root.IsVisible && _activeId == "home")
        {
            RefreshHome();
        }
    }

    /// <summary>外部选中变化后刷新选择与详情坞（只在当前面板依赖封包时调用）。</summary>
    private void RefreshSelectionFromExternal()
    {
        var beforePacket = _currentPacket?.Id;
        var beforeOrigin = _origin;
        RefreshPicker();
        if (_currentPacket?.Id == beforePacket && _origin == beforeOrigin)
        {
            return;
        }

        if (_vm.Find(_activeId) is { } panel)
        {
            BuildNav();
            ShowPanel(panel, _vm.Resolve(panel.Id, _currentPacket is not null));
        }
    }

    private enum PacketOrigin
    {
        None,
        Capture,
        Library,
    }
}
