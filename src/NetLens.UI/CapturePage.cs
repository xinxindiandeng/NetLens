namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;

/// <summary>
/// 抓包工作台（网卡通道，原型 <c>renderNicWs</c> §29.12 / easytshark 布局）：
/// 左侧 136px 分组导航卡片（数据包 / 通信会话 / 进程分析 / 统计分析）+ 主卡片（过滤表达式查询行 + 数据表 + 分页脚）+
/// 可收起右侧功能坞（由外壳承载）；包详情（协议树 / 字节）在独立窗口打开。
/// 纯视图（MVVM §30.1）：状态、行投影、计数、分页与显隐全部来自 <see cref="CaptureWorkbenchViewModel"/>，
/// 视图只构建控件树、绑定属性变化并把点击转发给视图模型命令。
/// </summary>
internal sealed class CapturePage : IDisposable
{
    private readonly CaptureWorkbenchViewModel _vm;
    private readonly MainWindow _host;
    private readonly PacketDetailWindow _dock;
    private readonly FilterBar _filterBar;
    private readonly GroupNav _nav;
    private readonly PagerBar _pager;
    private readonly ShellToolButton _inspectButton;
    private readonly TextBlock _footNote;
    private readonly Control _packetTable;
    private readonly Control _flowTable;
    private readonly Control _statTable;
    private readonly Control _processTable;
    private readonly BindingScope _scope = new();
    private readonly PacketContextMenu? _packetMenu;
    private Action<NicFlowRow>? _selectFlowRow;

    /// <summary>构建网卡工作台页。</summary>
    /// <param name="vm">网卡通道工作台视图模型（状态与命令的唯一来源）。</param>
    /// <param name="host">宿主窗口（详情坞依赖的剪贴板 / 导出 / 快捷键入口）。</param>
    public CapturePage(CaptureWorkbenchViewModel vm, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        _vm = vm;
        _host = host;
        // 包详情改为独立窗口：主界面只留表格，详情由工具栏 / 右键菜单按需打开
        _dock = new PacketDetailWindow(
            host,
            "网卡通道",
            (packetId, source, offset) => vm.LoadPacketHexAsync(packetId, source, offset),
            (packetId, source) => vm.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => vm.AddPacketNoteAsync(anchor, text),
            note => vm.RemovePacketNoteAsync(note),
            () => vm.SetInspect(false));
        // 备注在任一页面增删都发 NoteChanged：本页详情窗口按「包 + 来源」增量刷新
        EventHandler<NoteChanged> notesHandler = (_, change) => _dock.RefreshNotes(change);
        vm.NotesChanged += notesHandler;
        _scope.Add(() => vm.NotesChanged -= notesHandler);
        _packetMenu = host.ContextMenus is { } contextMenus ? new PacketContextMenu(contextMenus, host, host.Notifications) : null;
        Func<NicPacketRow, Control, Task>? packetMenu = _packetMenu is null ? null : PacketMenu;

        _filterBar = new FilterBar(vm.FilterBar);
        _scope.Add(() => _filterBar.Dispose());
        _nav = new GroupNav(CaptureWorkbenchViewModel.Navigation, (view, tab) => vm.SelectView(view, tab));
        _pager = new PagerBar(vm.Pager);
        _scope.Add(() => _pager.Dispose());

        _packetTable = Ui.TableList(
            BuildPacketColumns(),
            vm.PacketRows,
            row => vm.SelectPacket(row.Packet),
            "暂无数据包",
            "选择网卡后点击工具栏「开始抓包」；若已选分类，切回「全部数据包」可查看全部。",
            30,
            onSort: vm.SortPackets,
            contextMenu: packetMenu);
        _flowTable = Ui.TableList(
            BuildFlowColumns(),
            vm.FlowRows,
            row => vm.SelectPacket(row.FirstPacket),
            "当前分类无会话",
            "会话由包聚合而成（同传输层 + 同一对端点）；开始抓包或切换分类后显示。",
            30,
            onSort: vm.SortFlows,
            onListReady: select => _selectFlowRow = select);
        _statTable = Ui.TableList(
            BuildStatColumns(),
            vm.StatRows,
            null,
            "当前筛选无数据",
            "统计分析按字节占比排序；切换维度查看 IP / 协议 / 国家。",
            28);
        _processTable = Ui.TableList(
            BuildProcessColumns(),
            vm.ProcessRows,
            null,
            "当前筛选无进程流量",
            "进程归属来自 §21 的 PID / 套接字证据：无归属证据的流量归入「未知」。",
            30,
            "进程归属来自 §21 的 PID / 套接字证据：路径用于核对是否为目标进程，无归属证据的流量归入「未知」。");

        var tableHost = new Grid();
        tableHost.Children.Add(_packetTable);
        tableHost.Children.Add(_flowTable);
        tableHost.Children.Add(_statTable);
        tableHost.Children.Add(_processTable);

        _footNote = Ui.Text(vm.FootNote, 10.5, Ui.P.Muted);
        _footNote.VerticalAlignment = VerticalAlignment.Center;
        _inspectButton = new ShellToolButton("包详情", "cube", () => vm.ToggleInspectCommand.Execute(null), on: vm.InspectOpen);
        ToolTip.SetTip(_inspectButton.Root, "在独立窗口打开当前包的协议树 / 字节视图");
        var foot = new Border
        {
            BorderBrush = Ui.P.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 4, 8, 4),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                ColumnSpacing = 8,
                Children = { _footNote, _pager.Root, _inspectButton.Root },
            },
        };
        Grid.SetColumn(_pager.Root, 1);
        Grid.SetColumn(_inspectButton.Root, 2);

        var toolButton = new ShellToolButton("工具", "sliders", () => _host.ToggleDock());
        ToolTip.SetTip(toolButton.Root, "打开 / 收起右侧工具面板（功能坞）");
        _filterBar.AddRightExtra(toolButton.Root);

        var cardBody = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        cardBody.Children.Add(_filterBar.Root);
        cardBody.Children.Add(tableHost);
        cardBody.Children.Add(foot);

        var mainCard = new Border
        {
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = cardBody,
        };
        Grid.SetRow(tableHost, 1);
        Grid.SetRow(foot, 2);

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(10, 8, 10, 8),
        };
        root.Children.Add(_nav.Root);
        Grid.SetColumn(mainCard, 1);
        root.Children.Add(mainCard);
        Root = root;

        // ───────────── 绑定：视图模型属性 → 控件（视图不持有任何业务状态） ─────────────
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.View), () => _nav.SetActive(vm.View, vm.Tab));
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.Tab), () => _nav.SetActive(vm.View, vm.Tab));
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.Counts), () => _nav.SetCounts(vm.Counts));
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.IsPacketView), () => _packetTable.IsVisible = vm.IsPacketView);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.IsFlowView), () => _flowTable.IsVisible = vm.IsFlowView);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.IsStatView), () => _statTable.IsVisible = vm.IsStatView);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.IsProcessView), () => _processTable.IsVisible = vm.IsProcessView);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.ShowPager), () => _pager.Root.IsVisible = vm.ShowPager);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.ShowFootNote), () => _footNote.IsVisible = vm.ShowFootNote);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.FootNote), () => _footNote.Text = vm.FootNote);
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.InspectOpen), () =>
        {
            _inspectButton.SetOn(vm.InspectOpen);
            if (vm.InspectOpen)
            {
                _dock.Open(hexMode: false);
            }
            else if (_dock.IsVisible)
            {
                _dock.Hide();
            }
        });
        _scope.Watch(vm, nameof(CaptureWorkbenchViewModel.DetailText), () =>
        {
            if (vm.SelectedPacket is { } selected && ReferenceEquals(_dock.Current, selected))
            {
                _dock.SetDetail(vm.DetailDto, vm.DetailText);
            }
        });

        Action<PacketRowDto> onPacketSelected = packet => _dock.ShowPacket(packet);
        Action onSelectionCleared = () => _dock.ShowEmpty();
        Action<string> onDetailFailed = reason =>
        {
            if (_dock.Current is not null)
            {
                _dock.SetDetail(reason);
            }
        };
        vm.PacketSelected += onPacketSelected;
        vm.SelectionCleared += onSelectionCleared;
        vm.DetailFailed += onDetailFailed;
        _scope.Add(() =>
        {
            vm.PacketSelected -= onPacketSelected;
            vm.SelectionCleared -= onSelectionCleared;
            vm.DetailFailed -= onDetailFailed;
        });
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <inheritdoc />
    public void Dispose() => _scope.Dispose();

    private IReadOnlyList<UiColumn<NicPacketRow>> BuildPacketColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NicPacketRow>("序号", new GridLength(46), row => Ui.Text(row.Packet.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<NicPacketRow>("时间", new GridLength(74), row => Ui.Text(row.Time, 10, palette.Muted, mono: true), SortKey: "time"),
            new UiColumn<NicPacketRow>("源 IP", new GridLength(1.1, GridUnitType.Star), row => IpCell(row.Endpoints.SrcIp, row.SrcGeo), SortKey: "srcIp"),
            new UiColumn<NicPacketRow>("源归属地", new GridLength(110), row => GeoCell(row.SrcGeo)),
            new UiColumn<NicPacketRow>("源端口", new GridLength(54), row => Ui.Text(row.Endpoints.SrcPort, 10, palette.Muted, mono: true), SortKey: "srcPort"),
            new UiColumn<NicPacketRow>("目的 IP", new GridLength(1.1, GridUnitType.Star), row => IpCell(row.Endpoints.DstIp, row.DstGeo), SortKey: "dstIp"),
            new UiColumn<NicPacketRow>("目的归属地", new GridLength(110), row => GeoCell(row.DstGeo)),
            new UiColumn<NicPacketRow>("目的端口", new GridLength(60), row => Ui.Text(row.Endpoints.DstPort, 10, palette.Muted, mono: true), SortKey: "dstPort"),
            new UiColumn<NicPacketRow>("协议", new GridLength(70), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey), SortKey: "protocol"),
            new UiColumn<NicPacketRow>("长度", new GridLength(52), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true, SortKey: "size"),
            new UiColumn<NicPacketRow>("信息", new GridLength(1.6, GridUnitType.Star), row => Ui.Text(row.Info, 10.5, palette.Text, ellipsis: true), SortKey: "info"),
            new UiColumn<NicPacketRow>("操作", new GridLength(54), row => FlowActionCell(row)),
        ];
    }

    private static IReadOnlyList<UiColumn<NicFlowRow>> BuildFlowColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NicFlowRow>("端点 1", new GridLength(158), row => EndpointCell(row.Ep1, row.Geo1), SortKey: "ep1"),
            new UiColumn<NicFlowRow>("端点 2", new GridLength(158), row => EndpointCell(row.Ep2, row.Geo2), SortKey: "ep2"),
            new UiColumn<NicFlowRow>("进程", new GridLength(74), row => Ui.Text(row.ProcessName, 11, palette.Text, ellipsis: true), SortKey: "process"),
            new UiColumn<NicFlowRow>("应用协议", new GridLength(88), row => ProtoWithTransport(row), SortKey: "proto"),
            new UiColumn<NicFlowRow>("开始", new GridLength(62), row => Ui.Text(row.Start, 10, palette.Muted, mono: true), SortKey: "start"),
            new UiColumn<NicFlowRow>("持续", new GridLength(52), row => Ui.Text(row.Duration, 10, palette.Muted, mono: true), Right: true),
            new UiColumn<NicFlowRow>("包 / 字节", new GridLength(86), row => Ui.Text($"{row.Packets} / {row.Bytes} B", 10.5, palette.Text, mono: true), Right: true, SortKey: "bytes"),
            new UiColumn<NicFlowRow>("域名信息", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Domains, 10.5, palette.Muted, ellipsis: true), SortKey: "domains"),
        ];
    }

    private static IReadOnlyList<UiColumn<StatRow>> BuildStatColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<StatRow>("#", new GridLength(40), row => Ui.Text(row.Rank.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<StatRow>("对象", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Label, 11, palette.Text, ellipsis: true)),
            new UiColumn<StatRow>("包数", new GridLength(64), row => Ui.Text(row.Count.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<StatRow>("字节", new GridLength(84), row => Ui.Text($"{row.Bytes} B", 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<StatRow>("占比（按字节）", new GridLength(196), row => Ui.PercentBar(row.Pct)),
        ];
    }

    private static IReadOnlyList<UiColumn<NicProcessRow>> BuildProcessColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NicProcessRow>("进程", new GridLength(110), row => Ui.Text(row.Name, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<NicProcessRow>("可执行文件", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Path, 9.5, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<NicProcessRow>("包数", new GridLength(60), row => Ui.Text(row.Packets.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<NicProcessRow>("字节", new GridLength(84), row => Ui.Text($"{row.Bytes} B", 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<NicProcessRow>("会话", new GridLength(52), row => Ui.Text(row.Flows.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<NicProcessRow>("应用协议", new GridLength(160), row => Ui.Text(row.Protos, 10.5, palette.Muted, ellipsis: true)),
        ];
    }

    private static Grid IpCell(string ip, IpGeo geo)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 4 };
        var tag = Ui.CcTag(geo.Code, geo.Tone);
        tag.Margin = new Thickness(0, 0, 2, 0);
        Grid.SetColumn(tag, 0);
        var text = Ui.Text(ip, 10.5, Ui.P.Text, mono: true, ellipsis: true);
        Grid.SetColumn(text, 1);
        grid.Children.Add(tag);
        grid.Children.Add(text);
        ToolTip.SetTip(grid, string.IsNullOrEmpty(geo.Region) ? ip : $"{ip} · {geo.Region}");
        return grid;
    }

    /// <summary>归属地列（原型 <c>.c-geo</c>）：窄列优先显示「市 · 运营商」，悬停给出「国家 · 省 · 市 · 运营商」。</summary>
    private static TextBlock GeoCell(IpGeo geo)
    {
        var text = ShortGeo(geo);
        var block = Ui.Text(text, 10, Ui.P.Muted, ellipsis: true);
        var tip = string.IsNullOrEmpty(geo.Region) || string.Equals(geo.Country, geo.Region, StringComparison.Ordinal)
            ? text
            : $"{geo.Country} · {geo.Region}";
        ToolTip.SetTip(block, tip);
        return block;
    }

    /// <summary>去掉首段省份：列表列窄，城市和运营商比省份更有辨识度。</summary>
    private static string ShortGeo(IpGeo geo)
    {
        var region = geo.Region;
        if (string.IsNullOrEmpty(region) || string.Equals(region, geo.Country, StringComparison.Ordinal))
        {
            return geo.Country;
        }

        var parts = region.Split(" · ");
        return parts.Length <= 1 ? region : string.Join(" · ", parts[1..]);
    }

    /// <summary>操作列（原型 <c>.row-act</c>）：「会话」跳到该包所属会话并高亮对应会话行。</summary>
    private Border FlowActionCell(NicPacketRow row)
    {
        var button = Ui.Clickable(
            Ui.Text("会话", 9.5, Ui.P.Text),
            () => OpenFlow(row),
            bg: Ui.P.Surface,
            border: Ui.P.Border,
            radius: 4,
            padding: new Thickness(6, 1, 6, 1));
        ToolTip.SetTip(button, "查看相关会话");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    /// <summary>
    /// 数据包行右键菜单（§24.2）：分组、文案、快捷键与禁用原因来自上下文菜单用例的模型，
    /// 本页只提供能力落点（详情 / 字节视图 / 追踪流 / 改包 / 协议筛选 / 导出 / 复制字节）。
    /// </summary>
    private async Task PacketMenu(NicPacketRow row, Control anchor)
    {
        var packet = row.Packet;
        var bookmarked = await PacketBookmarkUi.IsBookmarkedAsync(_host.Bookmarks, packet.Id).ConfigureAwait(true);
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
                _vm.SelectPacket(packet);
                _vm.SetInspect(true);
            },
            OpenBinary = () =>
            {
                _vm.SelectPacket(packet);
                _vm.SetInspect(true);
                _dock.Open(hexMode: true);
            },
            Follow = _vm.CurrentSessionId is { } sessionId ? () => _host.OpenFollow(sessionId) : null,
            Modify = _vm.CurrentSessionId is { } modifySession
                ? () => _host.OpenModify(packet.Id, packet.Sequence, modifySession, packet.Flow)
                : null,
            AddNote = () =>
            {
                _vm.SelectPacket(packet);
                _vm.SetInspect(true);
                _dock.Open(hexMode: true);
                _dock.OpenPacketNote();
            },
            ToggleBookmark = () => PacketBookmarkUi.ToggleAsync(_host.Bookmarks, _host.Notifications, packet.Id),
            FilterApp = app =>
            {
                _vm.FilterBar.Expression = FilterExpressionBuilder.ByApp(app);
                _vm.FilterBar.ApplyCommand.Execute(null);
            },
            FilterProtocol = expression =>
            {
                _vm.FilterBar.Expression = expression;
                _vm.FilterBar.ApplyCommand.Execute(null);
            },
            Export = async () => { _ = await _host.ExportPacketPayloadAsync(packet.Id, PayloadExportFormat.Raw).ConfigureAwait(true); },
        };
        var data = new PacketMenuData(packet.Id, packet.Sequence, packet.Flow, packet.ProcessName, ProtocolKeyword(row), PacketSummary(row), TrafficAnalysis.ProtoLabel(packet), bookmarked);
        await _packetMenu!.ShowAsync(anchor, data, hooks).ConfigureAwait(true);
    }

    /// <summary>按协议筛选用的表达式关键字：映射到过滤 DSL 的布尔协议字段（如 <c>http</c> / <c>http2</c> / <c>tls</c> / <c>websocket</c>）。</summary>
    private static string? ProtocolKeyword(NicPacketRow row) => FilterExpressionBuilder.ProtocolKeyword(row.Packet.AppProtocol);

    /// <summary>包摘要（复制到剪贴板的一行文本：序号 + 时间 + 五元组 + 信息列）。</summary>
    private static string PacketSummary(NicPacketRow row)
    {
        var packet = row.Packet;
        var head = $"#{packet.Sequence.ToString(CultureInfo.InvariantCulture)} {row.Time}";
        var text = string.IsNullOrWhiteSpace(packet.Flow) ? head : $"{head} {packet.Flow}";
        return string.IsNullOrWhiteSpace(row.Info) ? text : $"{text} {row.Info}";
    }

    /// <summary>读取包原始字节（复制 Hex / 文本 / C 数组 / Base64 用）；不可读时返回 <c>null</c>。</summary>
    private async Task<byte[]?> LoadPacketBytesAsync(long packetId)
    {
        var hex = await _vm.LoadPacketHexAsync(packetId, ByteViewSource.RawFrame, 0).ConfigureAwait(true);
        if (hex is not { Hex.Length: > 0 })
        {
            return null;
        }

        // PacketHexDto.Hex 是带空格分组的十六进制文本（ToolboxFacade.ToHex），解析前先去掉空白。
        var compact = hex.Hex.Replace(" ", string.Empty, StringComparison.Ordinal);
        return compact.Length % 2 == 0 ? Convert.FromHexString(compact) : null;
    }

    /// <summary>跳到数据包所属会话（切换视图后由页面把会话表选中并滚动到对应行）。</summary>
    private void OpenFlow(NicPacketRow row)
    {
        _vm.OpenFlow(row.Packet);
        if (_vm.FlowFocusKey is { Length: > 0 } key
            && _vm.FlowRows.FirstOrDefault(flow => string.Equals(flow.Key, key, StringComparison.Ordinal)) is { } target)
        {
            _selectFlowRow?.Invoke(target);
        }
    }

    private static Grid EndpointCell(string endpoint, IpGeo geo)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 4 };
        var tag = Ui.CcTag(geo.Code, geo.Tone);
        Grid.SetColumn(tag, 0);
        var text = Ui.Text(endpoint, 10.5, Ui.P.Text, mono: true, ellipsis: true);
        Grid.SetColumn(text, 1);
        grid.Children.Add(tag);
        grid.Children.Add(text);
        if (!string.IsNullOrEmpty(geo.Region) && !string.Equals(geo.Region, geo.Country, StringComparison.Ordinal))
        {
            ToolTip.SetTip(grid, $"{geo.Country} · {geo.Region}");
        }

        return grid;
    }

    private static StackPanel ProtoWithTransport(NicFlowRow row)
    {
        var stack = Ui.HStack(4);
        stack.Children.Add(Ui.ProtoTag(row.ProtoLabel, row.ProtoKey));
        stack.Children.Add(Ui.Text(row.Transport, 9.5, Ui.P.Muted, mono: true));
        return stack;
    }
}
