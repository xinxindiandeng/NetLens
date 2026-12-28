namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Workspaces;
using NetLens.UI.Services;

/// <summary>
/// 抓包工作台（网卡通道，原型 <c>renderNicWs</c> §29.12）：四视图（数据包 / 通信会话 / 统计分析 / 进程分析）
/// + 分类子标签 + 右侧详情坞。视图数据全部由 <see cref="TrafficAnalysis"/> 纯函数从实时包表派生，
/// 分类与筛选只影响显示（CH22），不丢包、不改序号。
/// </summary>
internal sealed class CapturePage
{
    private static readonly (string Key, string Label)[] Views =
    [
        ("packet", "数据包"),
        ("flow", "通信会话"),
        ("stats", "统计分析"),
        ("process", "进程分析"),
    ];

    private static readonly (string Key, string Label)[] PacketTabs =
    [
        ("all", "全部数据包"),
        ("arp", "ARP"),
        ("icmp", "ICMP"),
        ("icmpv6", "ICMPv6"),
        ("tcp", "TCP"),
        ("udp", "UDP"),
        ("dns", "DNS"),
        ("http", "HTTP"),
        ("tls", "TLS"),
        ("ssh", "SSH"),
    ];

    private static readonly (string Key, string Label)[] FlowTabs =
    [
        ("all", "全部会话"),
        ("tcp", "TCP"),
        ("udp", "UDP"),
        ("dns", "DNS"),
        ("http", "HTTP"),
        ("tls", "TLS"),
        ("ssh", "SSH"),
    ];

    private static readonly (string Key, string Label)[] StatsTabs =
    [
        ("ip", "IP 统计"),
        ("protocol", "协议统计"),
        ("country", "国家统计"),
    ];

    private readonly CaptureViewModel _vm;
    private readonly MainWindow _host;
    private readonly IUiDispatcher _dispatcher;
    private readonly IPanelService? _panels;
    private readonly DetailDock _dock;
    private readonly FilterBar _filterBar = new();
    private readonly ViewBar _viewBar;
    private readonly SubBar _subBar;
    // F299：高频刷新的四张表改用批量集合，每轮刷新只发一条合并通知（30 Hz）。
    private readonly BatchObservableCollection<NicPacketRow> _packetRows = [];
    private readonly BatchObservableCollection<NicFlowRow> _flowRows = [];
    private readonly BatchObservableCollection<StatRow> _statRows = [];
    private readonly BatchObservableCollection<NicProcessRow> _processRows = [];
    private readonly Control _packetTable;
    private readonly Control _flowTable;
    private readonly Control _statTable;
    private readonly Control _processTable;
    private List<NicFlowRow> _flows = [];
    private string _view = "packet";
    private string _tab = "all";
    private bool _posted;
    // F201 列头排序（仅视图）：空键表示按默认顺序；键值见 TrafficAnalysis.PacketSortKeys / FlowSortKeys。
    private string _packetSortKey = string.Empty;
    private bool _packetSortDesc;
    private string _flowSortKey = string.Empty;
    private bool _flowSortDesc;
    // 参考 easytshark「监控网卡流量趋势」：视图栏右侧的最近 60 秒流量趋势条。
    private readonly TrafficTrendStrip _trend = new();

    /// <summary>构建网卡工作台页。</summary>
    /// <param name="vm">抓包视图模型。</param>
    /// <param name="host">宿主窗口。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    /// <param name="panels">面板服务（详情坞宽度读写 Kernel 布局状态）。</param>
    public CapturePage(CaptureViewModel vm, MainWindow host, IUiDispatcher dispatcher, IPanelService? panels = null)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _vm = vm;
        _host = host;
        _dispatcher = dispatcher;
        _panels = panels;
        _dock = new DetailDock(
            host,
            (packetId, source, offset) => _vm.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset),
            (packetId, source) => _vm.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => _vm.AddPacketNoteAsync(anchor, text),
            note => _vm.RemovePacketNoteAsync(note));
        // 备注在任一页面增删都发 NoteChanged：本页详情坞按「包 + 来源」增量刷新
        _vm.NotesChanged += (_, change) => _dock.RefreshNotes(change);
        _dock.SetChannel("网卡通道");
        _viewBar = new ViewBar(Views, _view, OnViewSelected);
        _viewBar.SetRightExtra(_trend);
        _subBar = new SubBar(OnTabSelected);

        _packetTable = Ui.TableList(
            BuildPacketColumns(),
            _packetRows,
            row => SelectPacket(row.Packet),
            "暂无数据包",
            "选择网卡后点击「启动」开始抓包；若已选分类，切回「全部数据包」可查看全部。",
            30,
            onSort: OnPacketSort);
        _flowTable = Ui.TableList(
            BuildFlowColumns(),
            _flowRows,
            row => SelectPacket(row.FirstPacket),
            "当前分类无会话",
            "会话由包聚合而成（同传输层 + 同一对端点）；开始抓包或切换分类后显示。",
            30,
            onSort: OnFlowSort);
        _statTable = Ui.TableList(
            BuildStatColumns(),
            _statRows,
            null,
            "当前筛选无数据",
            "统计分析按字节占比排序；切换维度查看 IP / 协议 / 国家。",
            28);
        _processTable = Ui.TableList(
            BuildProcessColumns(),
            _processRows,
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

        var left = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
        };
        left.Children.Add(_viewBar.Root);
        Grid.SetRow(_subBar.Root, 1);
        left.Children.Add(_subBar.Root);
        Grid.SetRow(tableHost, 2);
        left.Children.Add(tableHost);
        tableHost.Margin = new Thickness(0, 8, 0, 0);

        var splitter = Ui.DockSplitter(panels);
        var dockWidth = panels?.DockWidth ?? WorkspaceLayoutDefaults.DefaultDockWidth;
        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"*,Auto,{dockWidth:0}"),
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(left);
        Grid.SetColumn(splitter, 1);
        root.Children.Add(splitter);
        Grid.SetColumn(_dock.Root, 2);
        root.Children.Add(_dock.Root);
        _dock.Root.Margin = new Thickness(6, 0, 0, 0);

        Root = root;
        _vm.Packets.CollectionChanged += OnPacketsChanged;
        _vm.PropertyChanged += OnVmChanged;
        _filterBar.Changed += RefreshAll;
        _filterBar.ExpressionApplied += () => _ = _host.RunSafeAsync(ApplyExpressionAsync);
        SetView("packet", "all");
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>本通道的筛选栏控件（由主窗口放进筛选栏行；各通道筛选状态互不影响）。</summary>
    public Control FilterRoot => _filterBar.Root;

    /// <summary>当前筛选后显示的包数（工具栏「已显示」计数）。</summary>
    public int DisplayedCount { get; private set; }

    /// <summary>筛选结果数量变化（刷新后同步触发；主窗口据此刷新工具栏「已显示」，避免清空/筛选后计数滞后）。</summary>
    public event Action? DisplayedCountChanged;

    private IReadOnlyList<UiColumn<NicPacketRow>> BuildPacketColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<NicPacketRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true), SortKey: "time"),
            new UiColumn<NicPacketRow>("源 IP", new GridLength(108), row => IpCell(row.Endpoints.SrcIp, row.SrcGeo), SortKey: "srcIp"),
            new UiColumn<NicPacketRow>("归属地", new GridLength(74), row => Ui.Text(row.SrcGeo.Region, 10, palette.Muted, ellipsis: true)),
            new UiColumn<NicPacketRow>("源端口", new GridLength(42), row => Ui.Text(row.Endpoints.SrcPort, 10, palette.Muted, mono: true), SortKey: "srcPort"),
            new UiColumn<NicPacketRow>("目的 IP", new GridLength(108), row => IpCell(row.Endpoints.DstIp, row.DstGeo), SortKey: "dstIp"),
            new UiColumn<NicPacketRow>("归属地", new GridLength(74), row => Ui.Text(row.DstGeo.Region, 10, palette.Muted, ellipsis: true)),
            new UiColumn<NicPacketRow>("目的端口", new GridLength(48), row => Ui.Text(row.Endpoints.DstPort, 10, palette.Muted, mono: true), SortKey: "dstPort"),
            new UiColumn<NicPacketRow>("协议", new GridLength(62), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey), SortKey: "protocol"),
            new UiColumn<NicPacketRow>("大小", new GridLength(44), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true, SortKey: "size"),
            new UiColumn<NicPacketRow>("信息", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Info, 10.5, palette.Text, ellipsis: true), SortKey: "info"),
            new UiColumn<NicPacketRow>("操作", new GridLength(44), row => FlowJumpButton(row)),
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
        return grid;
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
        return grid;
    }

    private static StackPanel ProtoWithTransport(NicFlowRow row)
    {
        var stack = Ui.HStack(4);
        stack.Children.Add(Ui.ProtoTag(row.ProtoLabel, row.ProtoKey));
        stack.Children.Add(Ui.Text(row.Transport, 9.5, Ui.P.Muted, mono: true));
        return stack;
    }

    private Border FlowJumpButton(NicPacketRow row)
    {
        var button = Ui.Clickable(
            Ui.Text("会话", 10, Ui.P.Muted),
            () => OpenFlowOf(row.Packet),
            radius: 999,
            padding: new Thickness(6, 2, 6, 2));
        return button;
    }

    private void OpenFlowOf(PacketRowDto packet)
    {
        if (TrafficAnalysis.FlowKeyOf(packet).Length == 0)
        {
            return;
        }

        SetView("flow", "all");
    }

    private void OnViewSelected(string view) => SetView(view, DefaultTab(view));

    private void OnTabSelected(string tab)
    {
        _tab = tab;
        RefreshAll();
    }

    private static string DefaultTab(string view) => view == "stats" ? "ip" : "all";

    private void SetView(string view, string tab)
    {
        _view = view;
        _tab = tab;
        _viewBar.SetActive(view);
        _packetTable.IsVisible = view == "packet";
        _flowTable.IsVisible = view == "flow";
        _statTable.IsVisible = view == "stats";
        _processTable.IsVisible = view == "process";
        _subBar.Root.IsVisible = view != "process";
        RefreshAll();
    }

    private async Task ApplyExpressionAsync()
    {
        _vm.DisplayFilter = _filterBar.DisplayExpression;
        await _vm.ApplyDisplayFilterAsync().ConfigureAwait(true);
    }

    private void RefreshAll()
    {
        var previousDisplayed = DisplayedCount;
        var all = _vm.Packets.ToList();
        _filterBar.Refresh(all);
        var filtered = TrafficAnalysis.ApplyFilter(all, _filterBar.Filter);
        DisplayedCount = filtered.Count;
        _flows = TrafficAnalysis.Flows(filtered, null).ToList();
        // F199：多选网卡时状态栏展示「A + B」，单张仍显示名称。
        var iface = _vm.SelectedInterfaces.Count > 1
            ? string.Join(" + ", _vm.SelectedInterfaces.Select(item => item.Name))
            : _vm.SelectedInterface?.Name ?? "未选网卡";
        // 参考 easytshark「监控网卡流量趋势」：按捕获时间戳归桶出最近 60 秒每秒流量，柱条 + 当前速率读数。
        var trend = TrafficTrend.Build(all, DateTimeOffset.UtcNow, TrafficTrend.DefaultWindowSeconds);
        _trend.Update(trend);
        ToolTip.SetTip(_trend, $"最近 {trend.WindowSeconds} 秒流量趋势（柱高 = 每秒字节）· 峰值 {trend.PeakPackets} 包/s · {TrafficTrend.FormatByteRate(trend.PeakBytes)}");
        _viewBar.SetRight($"已捕获 {all.Count.ToString(CultureInfo.InvariantCulture)} · 会话 {_flows.Count.ToString(CultureInfo.InvariantCulture)} · {trend.LatestPackets.ToString(CultureInfo.InvariantCulture)} 包/s {TrafficTrend.FormatByteRate(trend.LatestBytes)} · {iface}");
        UpdateSubs(filtered);
        UpdateBody(filtered);
        // F299：一批行写入结束后显式冲刷——挂起的尾批不通知会让 ListBox 的 ItemCount 停留在旧值，
        // 点击行时 UpdateSelection 因 index >= ItemCount 被丢弃（表现为点行不选中、详情不联动）。
        _packetRows.Flush();
        _flowRows.Flush();
        _statRows.Flush();
        _processRows.Flush();
        if (_vm.SelectedPacket is null)
        {
            _dock.ShowEmpty();
        }

        // 计数变化放在刷新末尾通知：此时表格行已冲刷，主窗口读到的行数与「已显示」一致。
        if (DisplayedCount != previousDisplayed)
        {
            DisplayedCountChanged?.Invoke();
        }
    }

    private void UpdateSubs(IReadOnlyList<PacketRowDto> filtered)
    {
        if (_view == "process")
        {
            return;
        }

        var definitions = _view switch
        {
            "flow" => FlowTabs,
            "stats" => StatsTabs,
            _ => PacketTabs,
        };
        var items = new List<(string Key, string Label, int? Count)>(definitions.Length);
        foreach (var (key, label) in definitions)
        {
            int? count = _view switch
            {
                "packet" => filtered.Count(packet => TrafficAnalysis.MatchesNicCat(packet, key)),
                "flow" => _flows.Count(flow => key == "all" || flow.Cats.Contains(key, StringComparer.Ordinal)),
                _ => null,
            };
            items.Add((key, label, count));
        }

        _subBar.SetItems(items, _tab);
    }

    private void UpdateBody(IReadOnlyList<PacketRowDto> filtered)
    {
        switch (_view)
        {
            case "flow":
                // F201 列头排序仅视图：先按所选列键排序会话，再按分类标签过滤显示。
                var flows = _flowSortKey.Length > 0 ? TrafficAnalysis.SortFlowRows(_flows, _flowSortKey, _flowSortDesc) : _flows;
                _flowRows.Clear();
                foreach (var flow in flows)
                {
                    if (_tab == "all" || flow.Cats.Contains(_tab, StringComparer.Ordinal))
                    {
                        _flowRows.Add(flow);
                    }
                }

                break;
            case "stats":
                ReplaceAll(_statRows, TrafficAnalysis.Stats(_tab, filtered));
                break;
            case "process":
                ReplaceAll(_processRows, TrafficAnalysis.Processes(filtered, null));
                break;
            default:
                IReadOnlyList<NicPacketRow> packetRows = TrafficAnalysis.PacketRows(filtered.Where(packet => TrafficAnalysis.MatchesNicCat(packet, _tab)).ToList());
                if (_packetSortKey.Length > 0)
                {
                    packetRows = TrafficAnalysis.SortPacketRows(packetRows, _packetSortKey, _packetSortDesc);
                }

                SyncPacketRows(packetRows);
                break;
        }
    }

    private void SyncPacketRows(IReadOnlyList<NicPacketRow> next)
    {
        if (_packetSortKey.Length > 0)
        {
            // 排序态：行序由排序列决定，尾部追加语义不适用；与当前序列完全一致时不重建，
            // 否则每轮刷新都整表 Reset 会让选中行丢失并闪烁。
            if (SamePacketRows(_packetRows, next))
            {
                return;
            }

            _packetRows.Clear();
            foreach (var row in next)
            {
                _packetRows.Add(row);
            }

            return;
        }

        var prefix = true;
        for (var i = 0; i < _packetRows.Count && i < next.Count; i++)
        {
            if (_packetRows[i].Packet.Id != next[i].Packet.Id)
            {
                prefix = false;
                break;
            }
        }

        if (prefix && next.Count >= _packetRows.Count)
        {
            for (var i = _packetRows.Count; i < next.Count; i++)
            {
                _packetRows.Add(next[i]);
            }

            return;
        }

        _packetRows.Clear();
        foreach (var row in next)
        {
            _packetRows.Add(row);
        }
    }

    /// <summary>比较两份数据包行序列的包 Id 顺序是否一致（行内容随包 DTO 不变，Id 一致即同一行）。</summary>
    /// <param name="current">当前行序列。</param>
    /// <param name="next">新行序列。</param>
    private static bool SamePacketRows(BatchObservableCollection<NicPacketRow> current, IReadOnlyList<NicPacketRow> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (current[i].Packet.Id != next[i].Packet.Id)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>数据包表列头排序回调（F201：仅视图排序 —— 未选列 = 默认序号序，点击切换升序 / 降序 / 取消）。</summary>
    /// <param name="key">排序列键（空串 = 取消排序）。</param>
    /// <param name="desc">是否降序。</param>
    private void OnPacketSort(string key, bool desc)
    {
        _packetSortKey = key;
        _packetSortDesc = desc;
        RefreshAll();
    }

    /// <summary>会话表列头排序回调（F201：仅视图排序）。</summary>
    /// <param name="key">排序列键（空串 = 取消排序）。</param>
    /// <param name="desc">是否降序。</param>
    private void OnFlowSort(string key, bool desc)
    {
        _flowSortKey = key;
        _flowSortDesc = desc;
        RefreshAll();
    }

    private static void ReplaceAll<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private void SelectPacket(PacketRowDto packet)
    {
        _vm.SelectedPacket = packet;
        _dock.ShowPacket(packet);
        _ = _host.RunSafeAsync(async () =>
        {
            await _vm.InspectSelectedAsync().ConfigureAwait(true);
            if (ReferenceEquals(_dock.Current, packet) && _vm.StatusText.StartsWith("失败", StringComparison.Ordinal))
            {
                _dock.SetDetail(_vm.StatusText);
            }
        });
    }

    private void OnPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureViewModel.DetailText))
        {
            if (_vm.SelectedPacket is { } selected && ReferenceEquals(_dock.Current, selected))
            {
                _dock.SetDetail(_vm.DetailText);
            }

            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.SessionId) or nameof(CaptureViewModel.SelectedInterface) or nameof(CaptureViewModel.SelectedInterfaces) or nameof(CaptureViewModel.StatisticsText))
        {
            ScheduleRefresh();
        }
    }

    private void ScheduleRefresh()
    {
        if (_posted)
        {
            return;
        }

        _posted = true;
        _dispatcher.Post(() =>
        {
            _posted = false;
            RefreshAll();
        });
    }
}
