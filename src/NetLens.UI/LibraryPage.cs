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
    private readonly PacketDetailWindow _dock;
    private readonly List<(string Format, Border Root, TextBlock Label)> _formatChips = [];
    private readonly List<(string Mode, Border Root, TextBlock Label)> _modeChips = [];
    private readonly TextBlock _sessionTitle;
    private readonly PacketContextMenu? _packetMenu;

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
        // 包详情改为独立窗口：本页只保留导入 / 会话 / 包列表，详情由工具栏与右键菜单打开
        _dock = new PacketDetailWindow(
            host,
            "会话库",
            (packetId, source, offset) => _vm.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset),
            (packetId, source) => _vm.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => _vm.AddPacketNoteAsync(anchor, text),
            note => _vm.RemovePacketNoteAsync(note),
            onHidden: () => Remember(open: false));
        // 备注在任一页面增删都发 NoteChanged：本页详情窗口按「包 + 来源」增量刷新
        _vm.NotesChanged += (_, change) => _dock.RefreshNotes(change);

        // 左侧功能栏：内容宽度自适应（输入框占满剩余宽度），高度按行网格伸缩（会话表 / 搜索结果吃剩余高度）
        var left = BuildLeftPanel();
        var leftHost = new Border
        {
            Width = 300,
            Child = left,
            ClipToBounds = true,
        };

        _sessionTitle = Ui.Text("包列表", 12, palette.Text, FontWeight.SemiBold);
        var middle = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var header = Ui.HStack(8);
        header.Children.Add(_sessionTitle);
        var detailButton = new ShellToolButton("包详情", "cube", () =>
        {
            _dock.Open(hexMode: false);
            Remember(open: true);
        });
        ToolTip.SetTip(detailButton.Root, "在独立窗口打开当前包的协议树 / 字节视图");
        header.Children.Add(detailButton.Root);
        header.Margin = new Thickness(0, 0, 0, 8);
        middle.Children.Add(header);
        _packetMenu = ui.ContextMenus is { } contextMenus ? new PacketContextMenu(contextMenus, host, ui.Notifications) : null;
        Func<PacketRowDto, Control, Task>? packetMenu = _packetMenu is null ? null : PacketMenu;
        var packetTable = Ui.TableList(
            BuildPacketColumns(),
            _vm.PacketRows,
            row => SelectPacket(row),
            "选择左侧会话后显示包列表",
            "先在「导入」输入 pcap / pcapng / har 路径并导入，再在会话列表选择会话。",
            30,
            contextMenu: packetMenu);
        Grid.SetRow(packetTable, 1);
        middle.Children.Add(packetTable);

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(leftHost);
        Grid.SetColumn(middle, 1);
        root.Children.Add(middle);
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

    /// <summary>启动时恢复上次留存的包详情（会话 / 包已不存在时静默跳过）。</summary>
    /// <param name="sessionId">上次的会话 ID。</param>
    /// <param name="packetId">上次的包 ID。</param>
    internal async Task RestoreAsync(long sessionId, long packetId)
    {
        await _vm.OpenSessionAsync(sessionId).ConfigureAwait(true);
        if (_vm.PacketRows.FirstOrDefault(item => item.Id == packetId) is not { } row)
        {
            return;
        }

        SelectPacket(row);
        _dock.Open(hexMode: false);
        Remember(open: true);
    }

    /// <summary>写入「上次选中包详情」记忆（无选中包时不写，保留上一条）。</summary>
    /// <param name="open">详情窗口是否打开。</param>
    private void Remember(bool open) => UiDetailMemory.Save(_vm.CurrentSessionId, _dock.Current?.Id, open);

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

    private Grid BuildLeftPanel()
    {
        var palette = Ui.P;
        // 行网格：标题 / 操作行 Auto，会话表与搜索结果各占一个星号行（窗口变矮时同步收缩，不再被固定 190/130 像素裁掉）
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,*,Auto,Auto,Auto,Auto,*"),
            RowSpacing = 6,
        };

        void Place(Control control, int row)
        {
            Grid.SetRow(control, row);
            panel.Children.Add(control);
        }

        Place(SectionTitle("导入"), 0);
        var importRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        var importBox = Ui.Input(watermark: "pcap / pcapng / har 路径");
        importBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ImportPath)) { Source = _vm, Mode = BindingMode.TwoWay });
        importRow.Children.Add(importBox);
        var importBrowse = SmallButton("浏览", () => BrowseAsync("选择抓包文件", CaptureExtensions, save: false, path => _vm.ImportPath = path), primary: false);
        Grid.SetColumn(importBrowse, 1);
        importRow.Children.Add(importBrowse);
        var importGo = SmallButton("导入", () => TrackedAsync("导入抓包文件", () => _vm.ImportAsync()), primary: true);
        Grid.SetColumn(importGo, 2);
        importRow.Children.Add(importGo);
        Place(importRow, 1);

        Place(SectionTitle("导出"), 2);
        var formatRow = new WrapPanel { Orientation = Orientation.Horizontal };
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
                Margin = new Thickness(0, 0, 4, 2),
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

        Place(formatRow, 3);
        var exportRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        var exportBox = Ui.Input(watermark: "输出路径（留空导出到临时目录）");
        exportBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ExportPath)) { Source = _vm, Mode = BindingMode.TwoWay });
        exportRow.Children.Add(exportBox);
        var exportBrowse = SmallButton("浏览", () => BrowseAsync("导出会话", [$".{_vm.Format}"], save: true, path => _vm.ExportPath = path), primary: false);
        Grid.SetColumn(exportBrowse, 1);
        exportRow.Children.Add(exportBrowse);
        var exportGo = SmallButton("导出", () => TrackedAsync("导出会话", () => _vm.ExportAsync()), primary: false);
        Grid.SetColumn(exportGo, 2);
        exportRow.Children.Add(exportGo);
        Place(exportRow, 4);

        var sessionHeader = Ui.HStack(6);
        sessionHeader.Children.Add(SectionTitle("会话"));
        var refresh = SmallButton("刷新", () => _vm.RefreshAsync(), primary: false);
        refresh.Margin = new Thickness(0, 0, 0, 0);
        sessionHeader.Children.Add(refresh);
        Place(sessionHeader, 5);
        var sessionModeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        AddModeChip(sessionModeRow, "all");
        AddModeChip(sessionModeRow, "capture");
        AddModeChip(sessionModeRow, "proxy");
        Place(sessionModeRow, 6);
        var sessions = Ui.TableList(
            BuildSessionColumns(),
            _vm.SessionItems,
            item => _ = _host.RunSafeAsync(() => _vm.OpenSessionAsync(item.Id)),
            "还没有会话",
            "导入抓包文件后自动创建会话并选中。",
            28);
        sessions.MinHeight = 84;
        sessions.VerticalAlignment = VerticalAlignment.Stretch;
        Place(sessions, 7);

        Place(SectionTitle("显示过滤器"), 8);
        var filterRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        var filterBox = Ui.Input(watermark: "例如 tcp.port == 80", mono: true);
        filterBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.FilterExpression)) { Source = _vm, Mode = BindingMode.TwoWay });
        filterRow.Children.Add(filterBox);
        var applyFilter = SmallButton("应用", () => _vm.ApplyFilterAsync(), primary: false);
        Grid.SetColumn(applyFilter, 1);
        filterRow.Children.Add(applyFilter);
        Place(filterRow, 9);

        Place(SectionTitle("搜索（载荷关键字）"), 10);
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        var searchBox = Ui.Input(watermark: "载荷关键字", mono: true);
        searchBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.SearchText)) { Source = _vm, Mode = BindingMode.TwoWay });
        searchRow.Children.Add(searchBox);
        var runSearch = SmallButton("搜索", () => _vm.SearchAsync(), primary: false);
        Grid.SetColumn(runSearch, 1);
        searchRow.Children.Add(runSearch);
        Place(searchRow, 11);

        var hits = Ui.TableList(
            new List<UiColumn<RowItem>> { new("搜索结果", new GridLength(1, GridUnitType.Star), item => Ui.Text(item.Text, 10.5, palette.Text, ellipsis: true)) },
            _vm.SearchHits,
            SelectSearchHit,
            "无搜索结果",
            null,
            26);
        hits.MinHeight = 60;
        hits.VerticalAlignment = VerticalAlignment.Stretch;
        Place(hits, 12);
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

    /// <summary>
    /// 包行右键菜单（§24.2）：分组、文案、快捷键与禁用原因来自上下文菜单用例的模型，
    /// 本页提供详情 / 字节视图 / 追踪流 / 改包 / 导出 / 复制字节的落点。
    /// </summary>
    private async Task PacketMenu(PacketRowDto row, Control anchor)
    {
        var bookmarked = await PacketBookmarkUi.IsBookmarkedAsync(_ui.Bookmarks, row.Id).ConfigureAwait(true);
        var hooks = new PacketMenuHooks
        {
            LoadBytes = LoadPacketBytesAsync,
            LoadCurl = async id =>
            {
                var bytes = await LoadPacketBytesAsync(id).ConfigureAwait(true);
                return bytes is null ? null : HttpCurlBuilder.TryBuild(bytes);
            },
            OpenDetail = () =>
            {
                SelectPacket(row);
                _dock.Open(hexMode: false);
                Remember(open: true);
            },
            OpenBinary = () =>
            {
                SelectPacket(row);
                _dock.Open(hexMode: true);
                Remember(open: true);
            },
            Follow = _vm.CurrentSessionId is { } sessionId ? () => _host.OpenFollow(sessionId) : null,
            Modify = _vm.CurrentSessionId is { } modifySession
                ? () => _host.OpenModify(row.Id, row.Sequence, modifySession, row.Flow)
                : null,
            AddNote = () =>
            {
                SelectPacket(row);
                _dock.Open(hexMode: true);
                Remember(open: true);
                _dock.OpenPacketNote();
            },
            ToggleBookmark = () => PacketBookmarkUi.ToggleAsync(_ui.Bookmarks, _ui.Notifications, row.Id),
            FilterApp = app =>
            {
                _vm.FilterExpression = FilterExpressionBuilder.ByApp(app);
                _ = _host.RunSafeAsync(() => _vm.ApplyFilterAsync());
            },
            FilterProtocol = expression =>
            {
                _vm.FilterExpression = expression;
                _ = _host.RunSafeAsync(() => _vm.ApplyFilterAsync());
            },
            Export = async () => { _ = await _host.ExportPacketPayloadAsync(row.Id, PayloadExportFormat.Raw).ConfigureAwait(true); },
        };
        var data = new PacketMenuData(row.Id, row.Sequence, row.Flow, row.ProcessName, ProtocolKeyword(row), PacketSummary(row), TrafficAnalysis.ProtoLabel(row), bookmarked);
        await _packetMenu!.ShowAsync(anchor, data, hooks).ConfigureAwait(true);
    }

    /// <summary>按协议筛选用的表达式关键字：映射到过滤 DSL 的布尔协议字段（如 <c>http</c> / <c>http2</c> / <c>tls</c> / <c>websocket</c>）。</summary>
    private static string? ProtocolKeyword(PacketRowDto row) => FilterExpressionBuilder.ProtocolKeyword(row.AppProtocol);

    /// <summary>包摘要（复制到剪贴板的一行文本：序号 + 时间 + 五元组 + 信息列）。</summary>
    private static string PacketSummary(PacketRowDto row)
    {
        var head = $"#{row.Sequence.ToString(CultureInfo.InvariantCulture)} {row.Timestamp.ToLocalTime():HH:mm:ss.fff}";
        var text = string.IsNullOrWhiteSpace(row.Flow) ? head : $"{head} {row.Flow}";
        return string.IsNullOrWhiteSpace(row.InfoText) ? text : $"{text} {row.InfoText}";
    }

    /// <summary>读取包原始字节（复制 Hex / 文本 / C 数组 / Base64 用）；不可读时返回 <c>null</c>。</summary>
    private async Task<byte[]?> LoadPacketBytesAsync(long packetId)
    {
        var hex = await _vm.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, ByteViewSource.RawFrame, 0).ConfigureAwait(true);
        if (hex is not { Hex.Length: > 0 })
        {
            return null;
        }

        var compact = hex.Hex.Replace(" ", string.Empty, StringComparison.Ordinal);
        return compact.Length % 2 == 0 ? Convert.FromHexString(compact) : null;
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
    private void AddModeChip(Panel row, string mode)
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
            _dock.SetDetail(detail, _vm.DetailText);
        });
    }

    private void SelectPacket(PacketRowDto packet)
    {
        _dock.ShowPacket(packet);
        Remember(_dock.IsVisible);
        _ = _host.RunSafeAsync(async () =>
        {
            await _vm.InspectPacketAsync(packet.Id).ConfigureAwait(true);
            if (!ReferenceEquals(_dock.Current, packet))
            {
                return;
            }

            // 同一包再次选中时 DetailText 文本未变、属性通知不触发；显式回填，避免停在「正在读取协议树…」。
            var failed = _vm.StatusText.StartsWith("失败", StringComparison.Ordinal);
            _dock.SetDetail(
                failed ? null : _vm.LastInspectedDetail,
                failed ? _vm.StatusText : _vm.DetailText);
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
                _dock.SetDetail(_vm.LastInspectedDetail, _vm.DetailText);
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
