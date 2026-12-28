namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 会话管理页（原「会话与包」资料库）：导入 / 导出 / 会话列表 / 显示过滤 / 搜索 / 包列表 / 协议树详情。
/// 保留 <see cref="MainViewModel"/> 的全部既有行为，只换成原型风格的控件与布局（三栏：操作 + 包列表 + 详情坞）。
/// </summary>
internal sealed class LibraryPage
{
    private readonly MainViewModel _vm;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly DetailDock _dock;
    private readonly List<(string Format, Border Root, TextBlock Label)> _formatChips = [];
    private readonly List<(string Mode, Border Root, TextBlock Label)> _modeChips = [];
    private readonly TextBlock _sessionTitle;

    /// <summary>构建会话管理页。</summary>
    /// <param name="vm">会话与包视图模型。</param>
    /// <param name="host">宿主窗口。</param>
    /// <param name="ui">界面服务（文件选择 / 忙碌 / 通知）。</param>
    public LibraryPage(MainViewModel vm, MainWindow host, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        _vm = vm;
        _host = host;
        _ui = ui;
        var palette = Ui.P;
        _dock = new DetailDock(
            host,
            (packetId, source, offset) => _vm.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset),
            (packetId, source) => _vm.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => _vm.AddPacketNoteAsync(anchor, text),
            note => _vm.RemovePacketNoteAsync(note));
        // 备注在任一页面增删都发 NoteChanged：本页详情坞按「包 + 来源」增量刷新
        _vm.NotesChanged += (_, change) => _dock.RefreshNotes(change);
        _dock.SetChannel("会话库");

        var left = BuildLeftPanel();
        var leftScroll = new ScrollViewer
        {
            Content = left,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Width = 306,
        };

        _sessionTitle = Ui.Text("包列表", 12, palette.Text, FontWeight.SemiBold);
        var middle = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var header = Ui.HStack(8);
        header.Children.Add(_sessionTitle);
        header.Margin = new Thickness(0, 0, 0, 8);
        middle.Children.Add(header);
        var packetTable = Ui.TableList(
            BuildPacketColumns(),
            _vm.PacketRows,
            row => SelectPacket(row),
            "选择左侧会话后显示包列表",
            "先在「导入」输入 pcap / pcapng / har 路径并导入，再在会话列表选择会话。",
            30,
            contextMenu: PacketMenu);
        Grid.SetRow(packetTable, 1);
        middle.Children.Add(packetTable);

        var splitter = Ui.DockSplitter(ui.Panels);
        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"Auto,*,Auto,{ui.Panels.DockWidth:0}"),
            ColumnSpacing = 10,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(leftScroll);
        Grid.SetColumn(middle, 1);
        root.Children.Add(middle);
        Grid.SetColumn(splitter, 2);
        root.Children.Add(splitter);
        Grid.SetColumn(_dock.Root, 3);
        root.Children.Add(_dock.Root);
        Root = root;

        _vm.PropertyChanged += OnVmChanged;
        _vm.PacketRows.CollectionChanged += OnPacketsChanged;
        UpdateFormatChips();
        UpdateModeChips();
        UpdateSessionTitle();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>当前选中的包行（工具栏「改包」入口用；未选中为 <c>null</c>）。</summary>
    internal PacketRowDto? SelectedRow => _dock.Current;

    /// <summary>页面显示时刷新会话列表（刚结束的实时 / 代理会话无需手动点「刷新」即可出现在列表里）。</summary>
    public void OnShown() => _ = _host.RunSafeAsync(() => _vm.RefreshAsync());

    private static IReadOnlyList<UiColumn<SessionDto>> BuildSessionColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<SessionDto>("#", new GridLength(36), item => Ui.Text(item.Id.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<SessionDto>("名称", new GridLength(1, GridUnitType.Star), item => Ui.Text(item.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<SessionDto>("模式", new GridLength(42), item => Ui.ProtoTag(item.Mode == CaptureMode.Proxy ? "代理" : "抓包", item.Mode == CaptureMode.Proxy ? "clear" : "tcp")),
            new UiColumn<SessionDto>("包数", new GridLength(52), item => Ui.Text(item.PacketCount.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<SessionDto>("字节", new GridLength(68), item => Ui.Text(item.ByteCount.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<SessionDto>("开始", new GridLength(104), item => Ui.Text(item.StartedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<PacketRowDto>> BuildPacketColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<PacketRowDto>("序号", new GridLength(54), row => Ui.Text("#" + row.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<PacketRowDto>("时间", new GridLength(88), row => Ui.Text(row.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<PacketRowDto>("协议", new GridLength(74), row => ProtoCell(row)),
            new UiColumn<PacketRowDto>("应用协议", new GridLength(76), row => Ui.Text(row.AppProtocol == ProtocolId.Unknown ? "—" : TrafficAnalysis.ProtocolLabel(row.AppProtocol), 10.5, palette.Text, ellipsis: true)),
            new UiColumn<PacketRowDto>("方向", new GridLength(50), row => Ui.Text(DirectionLabel(row.Direction), 10, palette.Muted)),
            new UiColumn<PacketRowDto>("长度", new GridLength(52), row => Ui.Text(row.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<PacketRowDto>("结论", new GridLength(58), row => Ui.ProtoTag(TrafficAnalysis.VerdictLabel(row.Verdict), TrafficAnalysis.VerdictTagKey(TrafficAnalysis.VerdictKey(row.Verdict)))),
            new UiColumn<PacketRowDto>("流", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Flow ?? "—", 10.5, palette.Text, mono: true, ellipsis: true)),
        ];
    }

    private static string DirectionLabel(PacketDirection direction) => direction switch
    {
        PacketDirection.Outbound => "发送",
        PacketDirection.Inbound => "接收",
        _ => "—",
    };

    private static Border ProtoCell(PacketRowDto row)
    {
        var label = TrafficAnalysis.ProtoLabel(row);
        return Ui.ProtoTag(label, TrafficAnalysis.ProtoKeyOf(label));
    }

    private StackPanel BuildLeftPanel()
    {
        var palette = Ui.P;
        var panel = Ui.VStack(8);

        panel.Children.Add(SectionTitle("导入"));
        var importRow = Ui.HStack(6);
        var importBox = Ui.Input(watermark: "pcap / pcapng / har 路径");
        importBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ImportPath)) { Source = _vm, Mode = BindingMode.TwoWay });
        importBox.Width = 160;
        importRow.Children.Add(importBox);
        importRow.Children.Add(SmallButton("浏览", () => BrowseAsync("选择抓包文件", CaptureExtensions, save: false, path => _vm.ImportPath = path), primary: false));
        importRow.Children.Add(SmallButton("导入", () => TrackedAsync("导入抓包文件", () => _vm.ImportAsync()), primary: true));
        panel.Children.Add(importRow);

        panel.Children.Add(SectionTitle("导出"));
        var formatRow = Ui.HStack(4);
        foreach (var format in _vm.ExportFormats)
        {
            var label = Ui.Text(format, 10.5, palette.Muted, mono: true);
            var chip = new Border
            {
                Height = 20,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(999),
                BorderBrush = palette.Border,
                BorderThickness = new Thickness(1),
                Child = label,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var captured = format;
            chip.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                {
                    _vm.Format = captured;
                    e.Handled = true;
                }
            };
            _formatChips.Add((format, chip, label));
            formatRow.Children.Add(chip);
        }

        panel.Children.Add(formatRow);
        var exportRow = Ui.HStack(6);
        var exportBox = Ui.Input(watermark: "输出路径（留空导出到临时目录）");
        exportBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ExportPath)) { Source = _vm, Mode = BindingMode.TwoWay });
        exportBox.Width = 160;
        exportRow.Children.Add(exportBox);
        exportRow.Children.Add(SmallButton("浏览", () => BrowseAsync("导出会话", [$".{_vm.Format}"], save: true, path => _vm.ExportPath = path), primary: false));
        exportRow.Children.Add(SmallButton("导出", () => TrackedAsync("导出会话", () => _vm.ExportAsync()), primary: false));
        panel.Children.Add(exportRow);

        var sessionHeader = Ui.HStack(6);
        sessionHeader.Children.Add(SectionTitle("会话"));
        var refresh = SmallButton("刷新", () => _vm.RefreshAsync(), primary: false);
        refresh.Margin = new Thickness(0, 0, 0, 0);
        sessionHeader.Children.Add(refresh);
        panel.Children.Add(sessionHeader);
        var sessionModeRow = Ui.HStack(4);
        AddModeChip(sessionModeRow, "all");
        AddModeChip(sessionModeRow, "capture");
        AddModeChip(sessionModeRow, "proxy");
        panel.Children.Add(sessionModeRow);
        var sessions = Ui.TableList(
            BuildSessionColumns(),
            _vm.SessionItems,
            item => _ = _host.RunSafeAsync(() => _vm.OpenSessionAsync(item.Id)),
            "还没有会话",
            "导入抓包文件后自动创建会话并选中。",
            28);
        sessions.Height = 190;
        panel.Children.Add(sessions);

        panel.Children.Add(SectionTitle("显示过滤器"));
        var filterRow = Ui.HStack(6);
        var filterBox = Ui.Input(watermark: "例如 tcp.port == 80", mono: true);
        filterBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.FilterExpression)) { Source = _vm, Mode = BindingMode.TwoWay });
        filterBox.Width = 214;
        filterRow.Children.Add(filterBox);
        filterRow.Children.Add(SmallButton("应用", () => _vm.ApplyFilterAsync(), primary: false));
        panel.Children.Add(filterRow);

        panel.Children.Add(SectionTitle("搜索（载荷关键字）"));
        var searchRow = Ui.HStack(6);
        var searchBox = Ui.Input(watermark: "载荷关键字", mono: true);
        searchBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.SearchText)) { Source = _vm, Mode = BindingMode.TwoWay });
        searchBox.Width = 214;
        searchRow.Children.Add(searchBox);
        searchRow.Children.Add(SmallButton("搜索", () => _vm.SearchAsync(), primary: false));
        panel.Children.Add(searchRow);

        var hits = Ui.TableList(
            new List<UiColumn<RowItem>> { new("搜索结果", new GridLength(1, GridUnitType.Star), item => Ui.Text(item.Text, 10.5, palette.Text, ellipsis: true)) },
            _vm.SearchHits,
            SelectSearchHit,
            "无搜索结果",
            null,
            26);
        hits.Height = 130;
        panel.Children.Add(hits);
        return panel;
    }

    private static TextBlock SectionTitle(string text)
    {
        var block = Ui.Text(text, 10.5, Ui.P.Muted, FontWeight.SemiBold);
        block.Margin = new Thickness(0, 4, 0, 0);
        return block;
    }

    private Border SmallButton(string text, Func<Task> action, bool primary)
    {
        var palette = Ui.P;
        var content = Ui.Text(text, 10.5, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : FontWeight.Normal);
        return Ui.Clickable(
            content,
            () => _ = _host.RunSafeAsync(action),
            bg: primary ? palette.Accent : palette.Surface,
            hover: primary ? palette.Accent : palette.Hover,
            border: primary ? null : palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
    }

    /// <summary>可导入的抓包文件扩展名。</summary>
    private static readonly string[] CaptureExtensions = [".pcap", ".pcapng", ".har"];

    /// <summary>包行右键菜单（§24）：复制包号 / 复制五元组 / 查看详情 / 追踪流。</summary>
    private IReadOnlyList<(string Text, Action Invoke)> PacketMenu(PacketRowDto row)
    {
        var items = new List<(string Text, Action Invoke)>
        {
            ("复制包号", () => { _ = _host.CopyAsync(row.Sequence.ToString(CultureInfo.InvariantCulture)); }),
            ("查看详情", () => SelectPacket(row)),
        };
        if (!string.IsNullOrEmpty(row.Flow))
        {
            items.Insert(1, ("复制五元组", () => { _ = _host.CopyAsync(row.Flow); }));
        }

        if (_vm.CurrentSessionId is { } sessionId)
        {
            items.Add(("改包 / 封包…", () => _host.OpenModify(row.Id, row.Sequence, sessionId, row.Flow)));
            items.Add(("在追踪流中查看", () => _host.OpenFollow(sessionId)));
        }

        return items;
    }

    /// <summary>文件选择（§30.3 IFilePickerService）：取消返回空、不覆盖已有路径。</summary>
    private async Task BrowseAsync(string title, IReadOnlyList<string> extensions, bool save, Action<string> accept)
    {
        var options = new UiFilePickerOptions(title, extensions);
        string? path;
        if (save)
        {
            path = await _ui.Files.PickSaveAsync(options).ConfigureAwait(true);
        }
        else
        {
            var picked = await _ui.Files.PickOpenAsync(options).ConfigureAwait(true);
            path = picked.Count == 0 ? null : picked[0];
        }

        if (!string.IsNullOrEmpty(path))
        {
            accept(path);
        }
    }

    /// <summary>长任务包装：进入全局忙碌区间（§30.3 IShellBusyService），结束后按结果发通知（同码同文案去重）。</summary>
    private async Task TrackedAsync(string title, Func<Task> action)
    {
        using var lease = _ui.Busy.Begin(title);
        await action().ConfigureAwait(true);
        var failed = _vm.StatusText.StartsWith("失败", StringComparison.Ordinal);
        _ui.Notifications.Show(
            failed ? UiNotificationLevel.Error : UiNotificationLevel.Success,
            failed ? LogEvents.LibraryTaskFailed : LogEvents.LibraryTaskCompleted,
            _vm.StatusText);
    }

    private void UpdateFormatChips()
    {
        var palette = Ui.P;
        foreach (var (format, root, label) in _formatChips)
        {
            var on = string.Equals(format, _vm.Format, StringComparison.OrdinalIgnoreCase);
            root.Background = on ? palette.AccentSoft : palette.Transparent;
            root.BorderBrush = on ? palette.Transparent : palette.Border;
            label.Foreground = on ? palette.AccentText : palette.Muted;
            label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    /// <summary>加一个会话模式筛选 chip（全部 / 抓包 / 代理），点击即切换筛选。</summary>
    private void AddModeChip(StackPanel row, string mode)
    {
        var palette = Ui.P;
        var label = Ui.Text(ModeChipText(mode, 0), 10.5, palette.Muted, mono: true);
        var chip = new Border
        {
            Height = 20,
            Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(999),
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            Child = label,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
        };
        chip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _vm.SessionModeFilter = mode;
            e.Handled = true;
        };
        _modeChips.Add((mode, chip, label));
        row.Children.Add(chip);
    }

    private static string ModeChipText(string mode, int count) => mode switch
    {
        "capture" => $"抓包 {count}",
        "proxy" => $"代理 {count}",
        _ => $"全部 {count}",
    };

    private void UpdateModeChips()
    {
        var palette = Ui.P;
        var (all, capture, proxy) = _vm.SessionModeCounts;
        foreach (var (mode, root, label) in _modeChips)
        {
            var count = mode switch
            {
                "capture" => capture,
                "proxy" => proxy,
                _ => all,
            };
            label.Text = ModeChipText(mode, count);
            var on = string.Equals(_vm.SessionModeFilter, mode, StringComparison.Ordinal);
            root.Background = on ? palette.AccentSoft : palette.Transparent;
            root.BorderBrush = on ? palette.Transparent : palette.Border;
            label.Foreground = on ? palette.AccentText : palette.Muted;
            label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    private void UpdateSessionTitle()
    {
        var session = _vm.SelectedSession;
        _sessionTitle.Text = session is null
            ? "包列表"
            : $"包列表 · 会话 #{session.Id.ToString(CultureInfo.InvariantCulture)}「{session.Name}」";
    }

    /// <summary>
    /// 点击搜索结果：包在当前页（前 200 行）时走与包行一致的选中链路（完整行字段 + 详情坞 + 十六进制）；
    /// 不在当前页时读取包详情，用详情 DTO 组装最小行驱动详情坞（Flow 等列表摘要不进 DTO，显示「—」，
    /// 协议树与字节仍按包 ID 读取）。两条路都满足“点搜索结果即联动详情坞”。
    /// </summary>
    private void SelectSearchHit(RowItem item)
    {
        foreach (var row in _vm.PacketRows)
        {
            if (row.Id == item.Id)
            {
                SelectPacket(row);
                return;
            }
        }

        _ = _host.RunSafeAsync(async () =>
        {
            await _vm.InspectPacketAsync(item.Id).ConfigureAwait(true);
            if (_vm.CurrentPacketId != item.Id || _vm.LastInspectedDetail is not { } detail)
            {
                _dock.SetDetail(_vm.StatusText);
                return;
            }

            var stub = new PacketRowDto(
                detail.Id,
                detail.Sequence,
                detail.Timestamp,
                detail.TopProtocol,
                detail.AppProtocol,
                Flow: null,
                detail.CapturedLength,
                detail.OriginalLength,
                detail.Direction,
                detail.Verdict,
                detail.Experts.Count);
            _dock.ShowPacket(stub);
            _dock.SetDetail(_vm.DetailText);
        });
    }

    private void SelectPacket(PacketRowDto packet)
    {
        _dock.ShowPacket(packet);
        _ = _host.RunSafeAsync(async () =>
        {
            await _vm.InspectPacketAsync(packet.Id).ConfigureAwait(true);
            if (ReferenceEquals(_dock.Current, packet) && _vm.StatusText.StartsWith("失败", StringComparison.Ordinal))
            {
                _dock.SetDetail(_vm.StatusText);
            }
        });
    }

    private void OnPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm.CurrentPacketId is null)
        {
            _dock.ShowEmpty();
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.DetailText))
        {
            if (_dock.Current is { } current && _vm.CurrentPacketId == current.Id)
            {
                _dock.SetDetail(_vm.DetailText);
            }

            return;
        }

        if (e.PropertyName == nameof(MainViewModel.Format))
        {
            UpdateFormatChips();
        }
        else if (e.PropertyName is nameof(MainViewModel.SessionModeFilter) or nameof(MainViewModel.SessionModeCounts))
        {
            UpdateModeChips();
        }
        else if (e.PropertyName is nameof(MainViewModel.SelectedSession) or nameof(MainViewModel.CurrentSessionId))
        {
            UpdateSessionTitle();
        }
    }
}
