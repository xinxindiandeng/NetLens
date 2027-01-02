namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.UI.Services;

/// <summary>
/// 配置中心页（原型「配置中心」入口的落地形态）：抓包环境 / 网络接口 / 运行中应用 / 外观主题。
/// 只读展示视图模型已加载的真实状态；「刷新环境」重新调用 <see cref="CaptureViewModel.LoadAsync"/>。
/// </summary>
internal sealed class ConfigPage
{
    private readonly CaptureViewModel _capture;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly TextBlock _driver;
    private readonly TextBlock _mode;
    private readonly TextBlock _bpf;
    private readonly TextBlock _maxPackets;
    private readonly TextBlock _appCount;
    private readonly List<(UiAppearance Value, Border Root, TextBlock Label)> _appearanceChips = [];
    private readonly List<(string Id, Border Root, TextBlock Label)> _panelChips = [];
    private readonly Grid _shortcutGrid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
    private readonly List<(UiShortcutDefinition Definition, TextBlock Gesture)> _shortcutRows = [];
    private readonly TextBlock _shortcutStatus;

    /// <summary>构建配置中心页。</summary>
    /// <param name="capture">抓包视图模型。</param>
    /// <param name="host">宿主窗口。</param>
    /// <param name="ui">界面服务（外观 / 本地化）。</param>
    public ConfigPage(CaptureViewModel capture, MainWindow host, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        _capture = capture;
        _host = host;
        _ui = ui;
        var palette = Ui.P;
        _driver = ValueText();
        _mode = ValueText();
        _bpf = ValueText();
        _maxPackets = ValueText();
        _appCount = ValueText();
        _shortcutStatus = Ui.Text(string.Empty, 10.5, palette.Muted);
        _shortcutStatus.TextWrapping = TextWrapping.Wrap;

        var stack = Ui.VStack(12);
        stack.Margin = new Thickness(16);

        var title = Ui.HStack(8);
        title.Children.Add(Ui.Icon("gear", 16, palette.Text));
        title.Children.Add(Ui.Text("配置中心", 16, palette.Text, FontWeight.SemiBold));
        var refresh = Ui.Clickable(
            Ui.Text("刷新环境", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _capture.LoadAsync()),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(10, 3, 10, 3));
        title.Children.Add(refresh);
        stack.Children.Add(title);

        // 抓包环境
        var env = Ui.VStack(8);
        env.Children.Add(Ui.Text("抓包环境", 11, palette.Muted, FontWeight.SemiBold));
        var kv = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
            ColumnSpacing = 12,
        };
        AddKv(kv, 0, "抓包驱动", _driver);
        AddKv(kv, 1, "当前模式", _mode);
        AddKv(kv, 2, "BPF 过滤", _bpf);
        AddKv(kv, 3, "包数上限", _maxPackets);
        AddKv(kv, 4, "运行中应用", _appCount);
        AddKv(kv, 5, "外观主题", BuildAppearanceChips());
        env.Children.Add(kv);
        stack.Children.Add(Ui.Card(env));

        // 快捷键（F284）：默认键位只读展示 + 改键（捕获新组合、落盘、即时生效）
        stack.Children.Add(BuildShortcutCard());

        // 工作台面板（§26.3）：面板由各工作台页显式注册，这里只管显隐
        var panelCard = Ui.VStack(8);
        panelCard.Children.Add(Ui.Text("工作台面板", 11, palette.Muted, FontWeight.SemiBold));
        panelCard.Children.Add(Ui.Text("隐藏后对应视图页签与详情坞一起收起；每个工作台至少保留一个面板。", 10.5, palette.Muted));
        foreach (var region in _ui.Panels.Panels.Select(item => item.Region).Distinct())
        {
            panelCard.Children.Add(Ui.Text(region, 10.5, palette.Text, FontWeight.SemiBold));
            var regionRow = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var panel in _ui.Panels.Panels.Where(item => item.Region == region))
            {
                var text = Ui.Text(panel.Title, 10.5, palette.Muted);
                var chip = Chip(text);
                chip.Margin = new Thickness(0, 0, 4, 4);
                var id = panel.Id;
                chip.PointerPressed += (_, e) =>
                {
                    if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                    {
                        TogglePanel(id);
                        e.Handled = true;
                    }
                };
                _panelChips.Add((id, chip, text));
                regionRow.Children.Add(chip);
            }

            panelCard.Children.Add(regionRow);
        }

        stack.Children.Add(Ui.Card(panelCard));

        // 网络接口
        var ifaceGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Height = 280, RowSpacing = 8 };
        ifaceGrid.Children.Add(Ui.Text("网络接口", 11, palette.Muted, FontWeight.SemiBold));
        var ifaceTable = Ui.TableList(
            BuildInterfaceColumns(),
            _capture.Interfaces,
            null,
            "未发现可抓包接口",
            "需要安装 Npcap 并以管理员身份运行；点「刷新环境」重试。",
            28);
        Grid.SetRow(ifaceTable, 1);
        ifaceGrid.Children.Add(ifaceTable);
        stack.Children.Add(Ui.Card(ifaceGrid));

        // 运行中应用
        var appGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Height = 280, RowSpacing = 8 };
        appGrid.Children.Add(Ui.Text("运行中应用（按应用抓包的目标）", 11, palette.Muted, FontWeight.SemiBold));
        var appTable = Ui.TableList(
            BuildAppColumns(),
            _capture.RunningApps,
            null,
            "未发现运行中应用",
            "无法读取进程目录时列表为空；按应用抓包需要先选择应用。",
            28);
        Grid.SetRow(appTable, 1);
        appGrid.Children.Add(appTable);
        stack.Children.Add(Ui.Card(appGrid));

        Root = new Border
        {
            Background = palette.Bg,
            Child = new ScrollViewer
            {
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        _capture.PropertyChanged += OnCaptureChanged;
        UpdateValues();
        UpdatePanelChips();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.DriverText) or nameof(CaptureViewModel.SelectedMode) or nameof(CaptureViewModel.BpfFilter) or nameof(CaptureViewModel.MaxPacketsText))
        {
            UpdateValues();
        }
    }

    private void UpdateValues()
    {
        _driver.Text = _capture.DriverText;
        _mode.Text = _capture.SelectedMode;
        _bpf.Text = string.IsNullOrWhiteSpace(_capture.BpfFilter) ? "无" : _capture.BpfFilter;
        _maxPackets.Text = string.IsNullOrWhiteSpace(_capture.MaxPacketsText) ? "不限" : _capture.MaxPacketsText;
        _appCount.Text = $"{_capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个";
        UpdateAppearanceChips();
    }

    /// <summary>外观三档（跟随系统 / 亮色 / 暗色）：经 <see cref="IThemeService"/> 应用后重建控件树。</summary>
    private StackPanel BuildAppearanceChips()
    {
        var palette = Ui.P;
        var row = Ui.HStack(4);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var (value, label) in new[] { (UiAppearance.System, "跟随系统"), (UiAppearance.Light, "亮色"), (UiAppearance.Dark, "暗色") })
        {
            var text = Ui.Text(label, 10.5, palette.Muted);
            var chip = Chip(text);
            chip.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                {
                    _ = _host.RunSafeAsync(() => ApplyAppearanceAsync(value));
                    e.Handled = true;
                }
            };
            _appearanceChips.Add((value, chip, text));
            row.Children.Add(chip);
        }

        UpdateAppearanceChips();
        return row;
    }

    private async Task ApplyAppearanceAsync(UiAppearance appearance)
    {
        await _ui.Theme.ApplyAsync(appearance, _ui.Theme.Motion).ConfigureAwait(true);
        _host.Recreate();
    }

    private void UpdateAppearanceChips()
    {
        foreach (var (value, root, label) in _appearanceChips)
        {
            StyleChip(root, label, value == _ui.Theme.Appearance);
        }
    }

    /// <summary>快捷键卡片（F284）：每条命令一行「名称 / 当前手势 / 改键 / 恢复默认」+ 状态行。</summary>
    private Border BuildShortcutCard()
    {
        var palette = Ui.P;
        var card = Ui.VStack(8);
        card.Children.Add(Ui.Text("快捷键", 11, palette.Muted, FontWeight.SemiBold));
        var hint = Ui.Text(
            "点「改键」后按下新组合（Esc 取消）；无修饰键的字母 / 数字键不会被接受。改键立即生效并记忆到 %LocalAppData%\\NetLens\\ui-shortcuts.json。",
            10.5,
            palette.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        card.Children.Add(hint);

        foreach (var definition in UiShortcutMap.Defaults)
        {
            var row = _shortcutGrid.RowDefinitions.Count;
            _shortcutGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = Ui.Text(definition.Label, 10.5, palette.Text);
            var gesture = Ui.Text(UiShortcutMap.GestureOf(definition.Id), 10.5, palette.Text, mono: true);
            var rebind = ChipButton("改键", () => _ = _host.RunSafeAsync(() => RebindAsync(definition)));
            var reset = ChipButton("恢复默认", () => ResetShortcut(definition));
            Place(label, row, 0);
            Place(gesture, row, 1);
            Place(rebind, row, 2);
            Place(reset, row, 3);
            _shortcutRows.Add((definition, gesture));
        }

        card.Children.Add(_shortcutGrid);
        card.Children.Add(_shortcutStatus);
        UpdateShortcutRows();
        return Ui.Card(card);
    }

    private void Place(Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        _shortcutGrid.Children.Add(control);
    }

    private static Border ChipButton(string text, Action action) =>
        Ui.Clickable(
            Ui.Text(text, 10.5, Ui.P.Muted),
            action,
            border: Ui.P.Border,
            radius: 999,
            padding: new Thickness(8, 2, 8, 2));

    /// <summary>改键：捕获新组合后写入映射（非法组合 / 冲突在原位提示，不静默生效）。</summary>
    private async Task RebindAsync(UiShortcutDefinition definition)
    {
        var captured = await CaptureAsync(definition.Label).ConfigureAwait(true);
        if (captured is not { } keys)
        {
            return;
        }

        if (!UiShortcutMap.TrySet(definition.Id, keys.Key, keys.Modifiers, out var error))
        {
            _shortcutStatus.Text = "⚠ " + error;
            return;
        }

        _host.RefreshShortcutRegistry();
        UpdateShortcutRows();
        _shortcutStatus.Text = $"已改键：{definition.Label} → {UiShortcutMap.GestureOf(definition.Id)}（立即生效）。";
    }

    /// <summary>恢复一条命令的默认键位。</summary>
    private void ResetShortcut(UiShortcutDefinition definition)
    {
        UiShortcutMap.Reset(definition.Id);
        _host.RefreshShortcutRegistry();
        UpdateShortcutRows();
        _shortcutStatus.Text = $"已恢复默认：{definition.Label} → {UiShortcutMap.GestureOf(definition.Id)}。";
    }

    /// <summary>模态捕获下一个按键组合（Esc 取消；单独按修饰键忽略；关窗视为取消）。</summary>
    private Task<(Key Key, KeyModifiers Modifiers)?> CaptureAsync(string label)
    {
        var window = new Window
        {
            Title = "改键",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.P.Surface,
        };
        var hint = Ui.Text($"请按下新的快捷键组合：{label}\n按 Esc 取消。", 11, Ui.P.Text);
        hint.TextWrapping = TextWrapping.Wrap;
        window.Content = new Border { Padding = new Thickness(18), Child = hint };
        var tcs = new TaskCompletionSource<(Key Key, KeyModifiers Modifiers)?>();
        window.KeyDown += (_, e) =>
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            {
                return;
            }

            e.Handled = true;
            tcs.TrySetResult(e.Key == Key.Escape ? null : (e.Key, e.KeyModifiers));
            window.Close();
        };
        window.Closed += (_, _) => tcs.TrySetResult(null);
        _ = window.ShowDialog(_host);
        return tcs.Task;
    }

    /// <summary>刷新快捷键行的手势文本与状态行（已改键手势用强调色标注）。</summary>
    private void UpdateShortcutRows()
    {
        var customized = 0;
        foreach (var (definition, gesture) in _shortcutRows)
        {
            gesture.Text = UiShortcutMap.GestureOf(definition.Id);
            var changed = UiShortcutMap.IsCustomized(definition.Id);
            gesture.Foreground = changed ? Ui.P.AccentText : Ui.P.Text;
            if (changed)
            {
                customized++;
            }
        }

        _shortcutStatus.Text = customized == 0
            ? $"共 {_shortcutRows.Count.ToString(CultureInfo.InvariantCulture)} 条全局快捷键，全部为默认键位。"
            : $"共 {_shortcutRows.Count.ToString(CultureInfo.InvariantCulture)} 条全局快捷键，其中 {customized.ToString(CultureInfo.InvariantCulture)} 条已改键。";
    }

    /// <summary>切换面板显隐（§26.3）；每个工作台至少保留一个可见面板，否则拒绝并提示。</summary>
    private void TogglePanel(string id)
    {
        var panels = _ui.Panels.Panels;
        var target = panels.FirstOrDefault(item => item.Id == id);
        if (target is null)
        {
            return;
        }

        if (target.Visible && panels.Count(item => item.Region == target.Region && item.Visible) <= 1)
        {
            _ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, $"「{target.Region}」至少保留一个面板");
            return;
        }

        _ui.Panels.SetVisible(id, !target.Visible);
        UpdatePanelChips();
    }

    private void UpdatePanelChips()
    {
        var panels = _ui.Panels.Panels;
        foreach (var (id, root, label) in _panelChips)
        {
            StyleChip(root, label, panels.FirstOrDefault(item => item.Id == id)?.Visible ?? true);
        }
    }

    /// <summary>胶囊芯片外壳（外观与面板显隐共用）。</summary>
    private static Border Chip(TextBlock text) => new()
    {
        Height = 22,
        Padding = new Thickness(9, 0, 9, 0),
        CornerRadius = new CornerRadius(999),
        BorderThickness = new Thickness(1),
        BorderBrush = Ui.P.Border,
        Background = Ui.P.Transparent,
        Cursor = new Cursor(StandardCursorType.Hand),
        VerticalAlignment = VerticalAlignment.Center,
        Child = text,
    };

    private static void StyleChip(Border root, TextBlock label, bool on)
    {
        var palette = Ui.P;
        root.Background = on ? palette.AccentSoft : palette.Transparent;
        root.BorderBrush = on ? palette.Transparent : palette.Border;
        label.Foreground = on ? palette.AccentText : palette.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }

    private static IReadOnlyList<UiColumn<NetworkInterfaceDto>> BuildInterfaceColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NetworkInterfaceDto>("名称", new GridLength(150), item => Ui.Text(item.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<NetworkInterfaceDto>("状态", new GridLength(58), item => Ui.ProtoTag(item.IsUp ? "启用" : "停用", item.IsUp ? "dec" : "unknown")),
            new UiColumn<NetworkInterfaceDto>("回环", new GridLength(44), item => Ui.Text(item.IsLoopback ? "是" : "否", 10.5, palette.Muted)),
            new UiColumn<NetworkInterfaceDto>("地址", new GridLength(200), item => Ui.Text(item.Addresses.Count == 0 ? "—" : string.Join(" · ", item.Addresses), 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<NetworkInterfaceDto>("ID", new GridLength(1, GridUnitType.Star), item => Ui.Text(item.Id, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<RunningAppDto>> BuildAppColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<RunningAppDto>("名称", new GridLength(170), item => Ui.Text(item.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<RunningAppDto>("PID", new GridLength(72), item => Ui.Text(item.Pid.ToString(CultureInfo.InvariantCulture), 10.5, palette.Muted, mono: true), Right: true),
            new UiColumn<RunningAppDto>("路径", new GridLength(1, GridUnitType.Star), item => Ui.Text(string.IsNullOrEmpty(item.Path) ? "—" : item.Path, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static SelectableTextBlock ValueText() => new()
    {
        Text = "—",
        FontSize = 11,
        Foreground = Ui.P.Text,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Right,
        TextAlignment = TextAlignment.Right,
    };

    private static void AddKv(Grid grid, int row, string label, Control value)
    {
        var key = Ui.Text(label, 11, Ui.P.Muted);
        Grid.SetRow(key, row);
        Grid.SetColumn(key, 0);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(key);
        grid.Children.Add(value);
    }
}
