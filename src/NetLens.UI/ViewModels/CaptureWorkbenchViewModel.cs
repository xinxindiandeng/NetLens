namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 网卡通道工作台视图模型（原型 <c>renderNicWs</c> §29.12 / easytshark 布局）：
/// 分组导航（视图 + 分类 + 计数）、过滤表达式查询行、四张表的行投影（数据包 / 会话 / 统计 / 进程）、
/// 分页切片、底部检查面板显隐与列头排序。分类与筛选只影响显示（CH22），不丢包、不改序号。
/// 视图 <see cref="CapturePage"/> 只做绑定：把状态画出来、把点击转发给本视图模型。
/// </summary>
internal sealed class CaptureWorkbenchViewModel : ObservableObject, IDisposable
{
    /// <summary>每页条数。</summary>
    public const int PageSize = 200;

    private static readonly (string Label, string Expr)[] QuickChips =
    [
        ("TCP", "tcp"),
        ("UDP", "udp"),
        ("DNS", "dns"),
        ("TLS", "tls"),
        ("HTTP", "http"),
        ("ARP", "arp"),
    ];

    private readonly CaptureViewModel _capture;
    private readonly IUiDispatcher _dispatcher;
    private readonly PacketFilter _filter = new();
    private readonly BatchObservableCollection<NicPacketRow> _packetRows = [];
    private readonly BatchObservableCollection<NicFlowRow> _flowRows = [];
    private readonly BatchObservableCollection<StatRow> _statRows = [];
    private readonly BatchObservableCollection<NicProcessRow> _processRows = [];
    private IReadOnlyList<NicFlowRow> _flows = [];
    private string _view = "packet";
    private string _tab = "all";
    private bool _inspectOpen;
    private bool _posted;
    private string _packetSortKey = string.Empty;
    private bool _packetSortDesc;
    private string _flowSortKey = string.Empty;
    private bool _flowSortDesc;
    private string? _flowFocusKey;
    private int _displayedCount;
    private string _footNote = string.Empty;
    private IReadOnlyDictionary<string, int> _counts = new Dictionary<string, int>(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>构建网卡工作台视图模型并完成首次投影。</summary>
    /// <param name="capture">抓包视图模型（数据源）。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    public CaptureWorkbenchViewModel(CaptureViewModel capture, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _capture = capture;
        _dispatcher = dispatcher;
        FilterBar = new FilterBarViewModel(
            "过滤表达式：tcp.port == 443 · ip.addr == 10.0.2.15 · dns · arp …",
            QuickChips,
            ApplyExpressionAsync);
        Pager = new PagerViewModel(PageSize);
        Pager.PageChanged += OnPageChanged;
        ToggleInspectCommand = new RelayCommand(ToggleInspect);
        _capture.Packets.CollectionChanged += OnPacketsChanged;
        _capture.PropertyChanged += OnCaptureChanged;
        Refresh();
    }

    /// <summary>分组导航定义（原型 <c>NIC_NAV</c>）。</summary>
    public static IReadOnlyList<NavGroup> Navigation { get; } =
    [
        new("数据包", [
            new NavItem("packet", "all", "全部数据包"),
            new NavItem("packet", "arp", "ARP 数据包"),
            new NavItem("packet", "icmp", "ICMP 数据包"),
            new NavItem("packet", "icmpv6", "ICMPv6 数据包"),
        ]),
        new("通信会话", [
            new NavItem("flow", "tcp", "TCP 会话"),
            new NavItem("flow", "udp", "UDP 会话"),
            new NavItem("flow", "dns", "DNS 会话"),
            new NavItem("flow", "http", "HTTP 会话"),
            new NavItem("flow", "tls", "SSL/TLS 会话"),
            new NavItem("flow", "ssh", "SSH 会话"),
        ]),
        new("进程分析", [
            new NavItem("process", "all", "进程分析"),
        ]),
        new("统计分析", [
            new NavItem("stats", "ip", "IP 统计"),
            new NavItem("stats", "protocol", "协议统计"),
            new NavItem("stats", "country", "国家统计"),
        ]),
    ];

    /// <summary>过滤表达式查询行视图模型。</summary>
    public FilterBarViewModel FilterBar { get; }

    /// <summary>分页脚视图模型。</summary>
    public PagerViewModel Pager { get; }

    /// <summary>「字节面板」显隐命令。</summary>
    public RelayCommand ToggleInspectCommand { get; }

    /// <summary>数据包表行（当前页切片，按包序增量追加）。</summary>
    public BatchObservableCollection<NicPacketRow> PacketRows => _packetRows;

    /// <summary>会话表行（按分类过滤后）。</summary>
    public BatchObservableCollection<NicFlowRow> FlowRows => _flowRows;

    /// <summary>统计表行（按维度聚合）。</summary>
    public BatchObservableCollection<StatRow> StatRows => _statRows;

    /// <summary>进程分析表行。</summary>
    public BatchObservableCollection<NicProcessRow> ProcessRows => _processRows;

    /// <summary>当前视图键（packet / flow / stats / process）。</summary>
    public string View => _view;

    /// <summary>当前分类键。</summary>
    public string Tab => _tab;

    /// <summary>
    /// 数据包表「操作 · 会话」跳转目标会话键（空 / <c>null</c> 表示无高亮）。
    /// 由 <see cref="OpenFlow"/> 设置，页面据此在会话表选中并滚动到对应行；手动切换视图 / 分类时清除。
    /// </summary>
    public string? FlowFocusKey => _flowFocusKey;

    /// <summary>是否显示数据包表。</summary>
    public bool IsPacketView => _view == "packet";

    /// <summary>是否显示会话表。</summary>
    public bool IsFlowView => _view == "flow";

    /// <summary>是否显示统计表。</summary>
    public bool IsStatView => _view == "stats";

    /// <summary>是否显示进程表。</summary>
    public bool IsProcessView => _view == "process";

    /// <summary>是否显示分页脚（仅数据包视图）。</summary>
    public bool ShowPager => _view == "packet";

    /// <summary>是否显示分页脚左侧说明（非数据包视图）。</summary>
    public bool ShowFootNote => _view != "packet";

    /// <summary>底部协议解析与字节面板是否展开。</summary>
    public bool InspectOpen => _inspectOpen;

    /// <summary>筛选后显示的包数（状态栏「显示」与分页计数）。</summary>
    public int DisplayedCount => _displayedCount;

    /// <summary>分页脚左侧说明文本（会话 / 统计 / 进程视图）。</summary>
    public string FootNote => _footNote;

    /// <summary>各导航条目计数（键为 <see cref="NavItem.Key"/>）。</summary>
    public IReadOnlyDictionary<string, int> Counts => _counts;

    /// <summary>当前选中包（联动底部详情面板）。</summary>
    public PacketRowDto? SelectedPacket => _capture.SelectedPacket;

    /// <summary>当前抓包会话 ID（未开始 / 无会话时为 <c>null</c>；右键改包与追踪流用）。</summary>
    public long? CurrentSessionId => _capture.SessionId;

    /// <summary>当前选中包的协议树文本（详情面板展示）。</summary>
    public string DetailText => _capture.DetailText;

    /// <summary>当前选中包的结构化详情（详情面板折叠树用）。</summary>
    public PacketDetailDto? DetailDto => _capture.DetailDto;

    /// <summary>选中包（视图请求在详情面板展示该包）。</summary>
    public event Action<PacketRowDto>? PacketSelected;

    /// <summary>选中已清空（清空包表 / 重新过滤后，详情面板回到空态）。</summary>
    public event Action? SelectionCleared;

    /// <summary>协议树读取失败（详情面板展示失败原因）。</summary>
    public event Action<string>? DetailFailed;

    /// <summary>选区备注在任一页面增删（转发抓包视图模型的应用事件；详情坞据此增量刷新）。</summary>
    public event EventHandler<NetLens.Kernel.Events.NoteChanged>? NotesChanged
    {
        add => _capture.NotesChanged += value;
        remove => _capture.NotesChanged -= value;
    }

    /// <summary>按包 ID 与字节来源读取字节（详情坞字节视图用）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="offset">窗口起点偏移。</param>
    public Task<PacketHexDto?> LoadPacketHexAsync(long packetId, ByteViewSource source, int offset) =>
        _capture.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset);

    /// <summary>按包 ID 与字节来源读取选区备注（详情坞用）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    public Task<IReadOnlyList<PacketNote>> LoadPacketNotesAsync(long packetId, ByteViewSource source) =>
        _capture.LoadPacketNotesAsync(packetId, source);

    /// <summary>保存选区备注（详情坞用）；成功返回 <c>null</c>，失败返回原因。</summary>
    /// <param name="anchor">选区锚点。</param>
    /// <param name="text">备注文本。</param>
    public Task<string?> AddPacketNoteAsync(NoteAnchor anchor, string text) =>
        _capture.AddPacketNoteAsync(anchor, text);

    /// <summary>删除选区备注（详情坞用）；成功返回 <c>null</c>，失败返回原因。</summary>
    /// <param name="note">要删除的备注。</param>
    public Task<string?> RemovePacketNoteAsync(PacketNote note) =>
        _capture.RemovePacketNoteAsync(note);

    /// <summary>切换视图与分类（导航点击 / 命令面板 / 测试用）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="tab">分类键。</param>
    public void SelectView(string view, string tab)
    {
        _view = view;
        _tab = tab;
        _flowFocusKey = null;
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(Tab));
        OnPropertyChanged(nameof(FlowFocusKey));
        OnPropertyChanged(nameof(IsPacketView));
        OnPropertyChanged(nameof(IsFlowView));
        OnPropertyChanged(nameof(IsStatView));
        OnPropertyChanged(nameof(IsProcessView));
        OnPropertyChanged(nameof(ShowPager));
        OnPropertyChanged(nameof(ShowFootNote));
        Refresh();
    }

    /// <summary>
    /// 数据包表「操作 · 会话」动作（原型 <c>nic-flow-open</c>）：切到通信会话视图的「全部」分类，
    /// 记录该包所属会话键供页面选中高亮（<see cref="FlowFocusKey"/>）；不丢包、不改序号（CH22）。
    /// </summary>
    /// <param name="packet">数据包行对应的包 DTO。</param>
    public void OpenFlow(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        _flowFocusKey = TrafficAnalysis.FlowKeyOf(packet);
        _view = "flow";
        _tab = "all";
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(Tab));
        OnPropertyChanged(nameof(FlowFocusKey));
        OnPropertyChanged(nameof(IsPacketView));
        OnPropertyChanged(nameof(IsFlowView));
        OnPropertyChanged(nameof(IsStatView));
        OnPropertyChanged(nameof(IsProcessView));
        OnPropertyChanged(nameof(ShowPager));
        OnPropertyChanged(nameof(ShowFootNote));
        Refresh();
    }

    /// <summary>切换底部协议解析与字节面板显隐（分页脚「字节面板」/ 命令面板共用）。</summary>
    public void ToggleInspect() => SetInspect(!_inspectOpen);

    /// <summary>设置底部协议解析与字节面板显隐。</summary>
    /// <param name="open">是否展开。</param>
    public void SetInspect(bool open)
    {
        if (_inspectOpen == open)
        {
            return;
        }

        _inspectOpen = open;
        OnPropertyChanged(nameof(InspectOpen));
    }

    /// <summary>数据包表列头排序回调（F201：仅视图排序 —— 未选列 = 默认序号序，点击切换升序 / 降序 / 取消）。</summary>
    /// <param name="key">排序列键（空串 = 取消排序）。</param>
    /// <param name="desc">是否降序。</param>
    public void SortPackets(string key, bool desc)
    {
        _packetSortKey = key;
        _packetSortDesc = desc;
        Refresh();
    }

    /// <summary>会话表列头排序回调（F201：仅视图排序）。</summary>
    /// <param name="key">排序列键（空串 = 取消排序）。</param>
    /// <param name="desc">是否降序。</param>
    public void SortFlows(string key, bool desc)
    {
        _flowSortKey = key;
        _flowSortDesc = desc;
        Refresh();
    }

    /// <summary>选中包：写入抓包视图模型并通知视图在详情窗口展示并触发协议树读取（详情窗口由工具栏 / 右键菜单打开）。</summary>
    /// <param name="packet">包 DTO。</param>
    public void SelectPacket(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        _capture.SelectedPacket = packet;
        PacketSelected?.Invoke(packet);
        _ = RunSelectionAsync(packet);
    }

    /// <summary>按当前数据源重算过滤、计数、四张表与分页（幂等；清空 / 筛选 / 新包到达 / 轮询后调用）。</summary>
    public void Refresh()
    {
        var previousDisplayed = _displayedCount;

        // 集合本身实现 IReadOnlyList：过滤为空条件时 ApplyFilter 原样返回，不复制全表（GC 治理）。
        var all = (IReadOnlyList<PacketRowDto>)_capture.Packets;
        var filtered = TrafficAnalysis.ApplyFilter(all, _filter);
        _displayedCount = filtered.Count;
        FilterBar.SetCount(filtered.Count);
        _flows = TrafficAnalysis.Flows(filtered, null);
        var processes = TrafficAnalysis.Processes(filtered, null);
        _counts = BuildCounts(filtered, processes.Count);
        OnPropertyChanged(nameof(Counts));
        UpdateBody(filtered, processes);
        // F299：一批行写入结束后显式冲刷——挂起的尾批不通知会让 ListBox 的 ItemCount 停留在旧值，
        // 点击行时 UpdateSelection 因 index >= ItemCount 被丢弃（表现为点行不选中、详情不联动）。
        _packetRows.Flush();
        _flowRows.Flush();
        _statRows.Flush();
        _processRows.Flush();
        if (_capture.SelectedPacket is null)
        {
            SelectionCleared?.Invoke();
        }

        OnPropertyChanged(nameof(SelectedPacket));
        if (_displayedCount != previousDisplayed)
        {
            OnPropertyChanged(nameof(DisplayedCount));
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
        _capture.Packets.CollectionChanged -= OnPacketsChanged;
        _capture.PropertyChanged -= OnCaptureChanged;
        Pager.PageChanged -= OnPageChanged;
    }

    private async Task ApplyExpressionAsync(string expression)
    {
        _capture.DisplayFilter = expression;
        await _capture.ApplyDisplayFilterAsync().ConfigureAwait(true);
        Refresh();
    }

    private async Task RunSelectionAsync(PacketRowDto packet)
    {
        await _capture.InspectSelectedAsync().ConfigureAwait(true);
        if (!ReferenceEquals(_capture.SelectedPacket, packet))
        {
            return;
        }

        if (_capture.StatusText.StartsWith("失败", StringComparison.Ordinal))
        {
            DetailFailed?.Invoke(_capture.StatusText);
            return;
        }

        // 同一包再次选中时 DetailText 文本未变、SetProperty 不通知；显式通知让详情坞从「正在读取协议树…」刷成已读到的树。
        OnPropertyChanged(nameof(DetailText));
    }

    private void OnPageChanged(int page)
    {
        if (_view == "packet")
        {
            Refresh();
        }
    }

    private Dictionary<string, int> BuildCounts(IReadOnlyList<PacketRowDto> filtered, int processCount)
    {
        // 包分类单遍统计（分类掩码走每包元数据缓存，避免每个分类各扫一遍全表）。
        var total = filtered.Count;
        var arp = 0;
        var icmp = 0;
        var icmpv6 = 0;
        for (var i = 0; i < filtered.Count; i++)
        {
            var mask = TrafficAnalysis.NicCatMaskOf(filtered[i]);
            if ((mask & TrafficAnalysis.CatArp) != 0)
            {
                arp++;
            }

            if ((mask & TrafficAnalysis.CatIcmp) != 0)
            {
                icmp++;
            }

            if ((mask & TrafficAnalysis.CatIcmpv6) != 0)
            {
                icmpv6++;
            }
        }

        // 会话分类单遍统计（每个会话的分类集合很小）。
        var flowCounts = new Dictionary<string, int>(StringComparer.Ordinal) { ["all"] = _flows.Count };
        for (var i = 0; i < _flows.Count; i++)
        {
            var cats = _flows[i].Cats;
            for (var j = 0; j < cats.Count; j++)
            {
                flowCounts.TryGetValue(cats[j], out var current);
                flowCounts[cats[j]] = current + 1;
            }
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in Navigation)
        {
            foreach (var item in group.Items)
            {
                if (item.View == "packet")
                {
                    counts[item.Key] = item.Tab switch
                    {
                        "all" => total,
                        "arp" => arp,
                        "icmp" => icmp,
                        "icmpv6" => icmpv6,
                        _ => 0,
                    };
                }
                else if (item.View == "flow")
                {
                    flowCounts.TryGetValue(item.Tab, out var flowCount);
                    counts[item.Key] = flowCount;
                }
            }
        }

        counts["process:all"] = processCount;
        return counts;
    }

    private void UpdateBody(IReadOnlyList<PacketRowDto> filtered, IReadOnlyList<NicProcessRow> processes)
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

                SetFootNote($"共 {_flowRows.Count.ToString(CultureInfo.InvariantCulture)} 条会话 · 聚合键 = 传输层 + 端点对（不分方向）");
                break;
            case "stats":
                var stats = TrafficAnalysis.Stats(_tab, filtered);
                ReplaceAll(_statRows, stats);
                SetFootNote($"共 {stats.Count.ToString(CultureInfo.InvariantCulture)} 项统计 · 占比按字节计算 · 合计恒等于全量");
                break;
            case "process":
                ReplaceAll(_processRows, processes);
                SetFootNote($"共 {processes.Count.ToString(CultureInfo.InvariantCulture)} 个进程 · 归属来自 PID / 套接字证据");
                break;
            default:
                UpdatePacketBody(filtered);
                break;
        }
    }

    /// <summary>数据包表只投影当前页（分页 200 行）；排序态需要全量视图行才能定序，再切页。</summary>
    private void UpdatePacketBody(IReadOnlyList<PacketRowDto> filtered)
    {
        IReadOnlyList<PacketRowDto> matched = filtered;
        if (_tab != "all")
        {
            var tabRows = new List<PacketRowDto>(filtered.Count);
            for (var i = 0; i < filtered.Count; i++)
            {
                if (TrafficAnalysis.MatchesNicCat(filtered[i], _tab))
                {
                    tabRows.Add(filtered[i]);
                }
            }

            matched = tabRows;
        }

        if (_packetSortKey.Length > 0)
        {
            var sorted = TrafficAnalysis.SortPacketRows(TrafficAnalysis.PacketRows(matched), _packetSortKey, _packetSortDesc);
            Pager.SetTotal(sorted.Count);
            var (sortStart, sortEnd) = Pager.Slice(sorted.Count);
            SyncPacketRows(Slice(sorted, sortStart, sortEnd));
            return;
        }

        Pager.SetTotal(matched.Count);
        var (start, end) = Pager.Slice(matched.Count);
        SyncPacketRows(TrafficAnalysis.PacketRows(Slice(matched, start, end)));
    }

    private static List<T> Slice<T>(IReadOnlyList<T> items, int start, int end)
    {
        if (start >= end)
        {
            return [];
        }

        var slice = new List<T>(end - start);
        for (var i = start; i < end; i++)
        {
            slice.Add(items[i]);
        }

        return slice;
    }

    private void SetFootNote(string text)
    {
        if (string.Equals(_footNote, text, StringComparison.Ordinal))
        {
            return;
        }

        _footNote = text;
        OnPropertyChanged(nameof(FootNote));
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

    private static void ReplaceAll<T>(System.Collections.ObjectModel.ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private void OnPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureViewModel.DetailText))
        {
            OnPropertyChanged(nameof(DetailText));
            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.SelectedPacket))
        {
            OnPropertyChanged(nameof(SelectedPacket));
            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.SessionId) or nameof(CaptureViewModel.SelectedInterface) or nameof(CaptureViewModel.SelectedInterfaces) or nameof(CaptureViewModel.StatisticsText))
        {
            ScheduleRefresh();
        }
    }

    private void ScheduleRefresh()
    {
        if (_posted || _disposed)
        {
            return;
        }

        _posted = true;
        _dispatcher.Post(() =>
        {
            _posted = false;
            if (!_disposed)
            {
                Refresh();
            }
        });
    }
}
