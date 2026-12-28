namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 应用 / Web 抓包工作台（原型 <c>renderTxnWs</c> §29.13）：四视图（请求列表 / 应用或域名会话 / 统计分析 / 拦截或断点改写）。
/// 应用通道读实时应用抓包（<see cref="CaptureViewModel"/>），Web 通道读导入会话（<see cref="MainViewModel"/> 的当前会话包）；
/// 视图数据全部由 <see cref="TrafficAnalysis"/> 纯函数派生，未解析字段按 CH25 显示「—」，不伪造方法 / 路径。
/// </summary>
internal sealed class TxnWorkbenchPage
{
    private static readonly (string Key, string Label)[] AppReqTabs =
    [
        ("all", "全部请求"),
        ("http", "HTTP"),
        ("https", "HTTPS"),
        ("ws", "WebSocket"),
        ("blocked", "已拦截"),
        ("modified", "已修改"),
    ];

    private static readonly (string Key, string Label)[] AppGroupTabs =
    [
        ("all", "全部应用"),
        ("running", "运行中"),
        ("other", "其他应用"),
    ];

    private static readonly (string Key, string Label)[] AppStatsTabs =
    [
        ("app", "应用"),
        ("host", "域名"),
        ("status", "处理结果"),
        ("proto", "协议"),
    ];

    private static readonly (string Key, string Label)[] WebReqTabs =
    [
        ("all", "全部请求"),
        ("http1", "HTTP/1.1"),
        ("http2", "HTTP/2"),
        ("ws", "WebSocket"),
        ("tunnel", "隧道"),
        ("blocked", "已拦截"),
    ];

    private static readonly (string Key, string Label)[] WebGroupTabs =
    [
        ("all", "全部域名"),
        ("dec", "已解密"),
        ("tunnel", "隧道"),
    ];

    private static readonly (string Key, string Label)[] WebStatsTabs =
    [
        ("host", "域名"),
        ("status", "处理结果"),
        ("method", "方法"),
        ("proto", "协议"),
    ];

    private readonly string _mode;
    private readonly CaptureViewModel _capture;
    private readonly MainViewModel _library;
    private readonly MainWindow _host;
    private readonly IUiDispatcher _dispatcher;
    private readonly IPanelService _panels;
    private readonly string _panelRegion;
    private readonly (string Key, string Label)[] _views;
    private readonly DetailDock _dock;
    private readonly FilterBar _filterBar = new();
    private readonly ViewBar _viewBar;
    private readonly SubBar _subBar;
    // F299：事务工作台的请求/分组/统计/阻塞表随抓包实时刷新，改用批量集合合并通知。
    private readonly BatchObservableCollection<TxnRow> _reqRows = [];
    private readonly BatchObservableCollection<TxnGroupRow> _groupRows = [];
    private readonly BatchObservableCollection<StatRow> _statRows = [];
    private readonly BatchObservableCollection<TxnRow> _blockRows = [];
    private readonly Control _reqTable;
    private readonly Control _groupTable;
    private readonly ContentControl _statHost = new();
    private readonly Control _blockTable;
    private readonly Grid _body;
    private readonly Control _dockSplitter;
    private IReadOnlyList<TxnGroupRow> _groups = [];
    private string _view = "req";
    private string _tab = "all";
    private string _statDim = string.Empty;
    private bool _posted;

    /// <summary>构建应用 / Web 工作台页。</summary>
    /// <param name="mode">通道：<c>app</c> 或 <c>web</c>。</param>
    /// <param name="capture">实时抓包视图模型（应用通道数据源）。</param>
    /// <param name="library">会话与包视图模型（Web 通道数据源）。</param>
    /// <param name="host">宿主窗口。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    /// <param name="panels">面板注册与显隐（§26.3 工作台面板框架）。</param>
    public TxnWorkbenchPage(string mode, CaptureViewModel capture, MainViewModel library, MainWindow host, IUiDispatcher dispatcher, IPanelService panels)
    {
        ArgumentException.ThrowIfNullOrEmpty(mode);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(panels);
        _mode = mode;
        _capture = capture;
        _library = library;
        _host = host;
        _dispatcher = dispatcher;
        _panels = panels;
        _panelRegion = mode == "app" ? "应用工作台" : "Web 工作台";
        var app = mode == "app";

        _views =
        [
            ("req", "请求列表"),
            ("group", app ? "应用会话" : "域名会话"),
            ("stats", "统计分析"),
            ("block", app ? "拦截改写" : "断点改写"),
        ];

        _dock = new DetailDock(
            host,
            (packetId, source, offset) => app
                ? _capture.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset)
                : _library.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset),
            (packetId, source) => app
                ? _capture.LoadPacketNotesAsync(packetId, source)
                : _library.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => app
                ? _capture.AddPacketNoteAsync(anchor, text)
                : _library.AddPacketNoteAsync(anchor, text),
            note => app
                ? _capture.RemovePacketNoteAsync(note)
                : _library.RemovePacketNoteAsync(note));
        // 备注在任一页面增删都发应用事件 NoteChanged（两个视图模型均转发全部事件）：本页只订一个源，避免重复重读
        if (app)
        {
            _capture.NotesChanged += (_, change) => _dock.RefreshNotes(change);
        }
        else
        {
            _library.NotesChanged += (_, change) => _dock.RefreshNotes(change);
        }
        _dock.SetChannel(app ? "应用通道" : "Web 通道");

        // §26.3 W1：面板显式注册（禁止反射扫描）；注册后由配置中心控制显隐，切换逻辑只在 ApplyPanelLayout。
        foreach (var (key, label) in _views)
        {
            _panels.Register(new UiPanelDescriptor(PanelId(key), label, _panelRegion));
        }

        _panels.Register(new UiPanelDescriptor(PanelId(DockPanelKey), "详情坞", _panelRegion));
        _panels.Changed += OnPanelsChanged;
        _viewBar = new ViewBar(_views, _view, OnViewSelected);
        _subBar = new SubBar(OnTabSelected);

        _reqTable = Ui.TableList(
            app ? BuildAppReqColumns() : BuildWebReqColumns(),
            _reqRows,
            row => SelectPacket(row.Packet),
            "当前分类无匹配请求",
            app
                ? "选择目标应用后点击工具栏「启动」开始应用抓包；若已选分类，切回「全部请求」可查看全部。"
                : "在「会话管理」导入抓包文件（pcap / pcapng / har）并选择会话后显示；若已选分类，切回「全部请求」可查看全部。",
            30,
            contextMenu: ReqMenu);
        _groupTable = Ui.TableList(
            app ? BuildAppGroupColumns() : BuildWebGroupColumns(),
            _groupRows,
            row => SelectPacket(row.FirstPacket),
            "当前筛选无会话",
            app ? "应用会话按进程聚合；进程归属来自 §21 证据，无证据时归入「未知」。" : "域名会话按主机聚合；未解密流量只呈现主机与字节，不伪造方法与路径（CH25）。",
            30);
        _blockTable = Ui.TableList(
            BuildBlockColumns(),
            _blockRows,
            row => SelectPacket(row.Packet),
            "没有拦截 / 修改的记录",
            app
                ? "命中拦截规则的事务会停在这里等待放行，被修改的事务标注处理结果；当前数据中处理结论均为「放行」。"
                : "命中断点的事务会在这里排队，修改后放行；当前数据中处理结论均为「放行」。",
            30,
            app
                ? "拦截与修改是 FatbeansCreater 的核心改写路径：命中拦截规则的事务停在这里等待放行，被修改的事务标注处理结果并可回放。"
                : "断点与改写是 Reqable 的核心调试路径：命中断点的事务在这里排队，修改后放行；未命中的请求不会进入本视图。");

        var tableHost = new Grid();
        tableHost.Children.Add(_reqTable);
        tableHost.Children.Add(_groupTable);
        tableHost.Children.Add(_statHost);
        tableHost.Children.Add(_blockTable);

        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        left.Children.Add(_viewBar.Root);
        Grid.SetRow(_subBar.Root, 1);
        left.Children.Add(_subBar.Root);
        Grid.SetRow(tableHost, 2);
        left.Children.Add(tableHost);
        tableHost.Margin = new Thickness(0, 8, 0, 0);

        _dockSplitter = Ui.DockSplitter(_panels);
        _body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"*,Auto,{_panels.DockWidth:0}"),
            Margin = new Thickness(12, 10, 12, 10),
        };
        _body.Children.Add(left);
        Grid.SetColumn(_dockSplitter, 1);
        _body.Children.Add(_dockSplitter);
        Grid.SetColumn(_dock.Root, 2);
        _body.Children.Add(_dock.Root);
        _dock.Root.Margin = new Thickness(6, 0, 0, 0);
        Root = _body;

        if (app)
        {
            _capture.Packets.CollectionChanged += OnCapturePacketsChanged;
            _capture.PropertyChanged += OnCaptureChanged;
        }
        else
        {
            _library.PacketRows.CollectionChanged += OnLibraryPacketsChanged;
            _library.PropertyChanged += OnLibraryChanged;
        }

        _filterBar.Changed += RefreshAll;
        _filterBar.ExpressionApplied += () => _ = _host.RunSafeAsync(ApplyExpressionAsync);
        SetView("req", "all");
        ApplyPanelLayout();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>本通道的筛选栏控件（由主窗口放进筛选栏行）。</summary>
    public Control FilterRoot => _filterBar.Root;

    /// <summary>当前筛选后显示的包数（工具栏「已显示」计数）。</summary>
    public int DisplayedCount { get; private set; }

    /// <summary>筛选结果数量变化（刷新后同步触发；主窗口据此刷新工具栏「已显示」，避免清空/筛选后计数滞后）。</summary>
    public event Action? DisplayedCountChanged;

    /// <summary>当前选中的包（请求 / 分组 / 拦截视图点击行后联动详情坞；无选中为 <c>null</c>）。</summary>
    public PacketRowDto? SelectedPacket => _dock.Current;

    private bool IsApp => _mode == "app";

    private string? ProcessName => IsApp ? _capture.SelectedApp?.Name : null;

    private string OwnerKey => IsApp && _capture.SelectedApp is not null ? "inferred" : "unknown";

    private static IReadOnlyList<UiColumn<TxnRow>> BuildAppReqColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(82), row => Ui.Text(row.ProcessName, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(38), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(64), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("主机", new GridLength(116), row => Ui.Text(row.Host, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<TxnRow>("路径", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Path, 10.5, palette.Muted, ellipsis: true)),
            new UiColumn<TxnRow>("状态", new GridLength(62), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(42), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("归属", new GridLength(50), row => Ui.OwnerTag(row.OwnerLabel, row.OwnerKey)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnRow>> BuildWebReqColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(82), row => Ui.Text(row.ProcessName, 11, palette.Text, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(38), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(64), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("域名", new GridLength(136), row => Ui.Text(row.Host, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<TxnRow>("路径", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Path, 10.5, palette.Muted, ellipsis: true)),
            new UiColumn<TxnRow>("状态", new GridLength(62), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(42), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("加密", new GridLength(56), row => CryptoCell(row)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnGroupRow>> BuildAppGroupColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnGroupRow>("应用", new GridLength(100), row => Ui.Text(row.Title, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<TxnGroupRow>("状态", new GridLength(62), row => Ui.ProtoTag(row.RunningLabel, row.Running ? "dec" : "unknown")),
            new UiColumn<TxnGroupRow>("请求数", new GridLength(52), row => Ui.Text(row.Reqs.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnGroupRow>("主机数", new GridLength(52), row => Ui.Text(row.HostCount.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnGroupRow>("流量", new GridLength(76), row => Ui.Text($"{row.Bytes} B", 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnGroupRow>("协议", new GridLength(128), row => Ui.Text(row.Protos, 10.5, palette.Muted, ellipsis: true)),
            new UiColumn<TxnGroupRow>("归属", new GridLength(50), row => Ui.OwnerTag(row.OwnerLabel, row.OwnerKey)),
            new UiColumn<TxnGroupRow>("首末时间", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Range, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnGroupRow>> BuildWebGroupColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnGroupRow>("域名", new GridLength(132), row => Ui.Text(row.Title, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<TxnGroupRow>("请求数", new GridLength(52), row => Ui.Text(row.Reqs.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnGroupRow>("协议", new GridLength(128), row => Ui.Text(row.Protos, 10.5, palette.Muted, ellipsis: true)),
            new UiColumn<TxnGroupRow>("流量", new GridLength(76), row => Ui.Text($"{row.Bytes} B", 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnGroupRow>("处理结果", new GridLength(1, GridUnitType.Star), row => string.IsNullOrEmpty(row.StatusSummary)
                ? Ui.Text("全部放行", 10.5, palette.Muted)
                : Ui.Text(row.StatusSummary, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<TxnGroupRow>("加密", new GridLength(60), row => Ui.ProtoTag(row.CryptoLabel, row.CryptoKey)),
            new UiColumn<TxnGroupRow>("首末时间", new GridLength(112), row => Ui.Text(row.Range, 10, palette.Muted, mono: true, ellipsis: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnRow>> BuildBlockColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(82), row => Ui.Text(row.ProcessName, 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(38), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("地址", new GridLength(1, GridUnitType.Star), row => AddressCell(row)),
            new UiColumn<TxnRow>("处理结果", new GridLength(62), row => Ui.ProtoTag(row.StatusLabel, TrafficAnalysis.VerdictTagKey(row.StatusKey))),
            new UiColumn<TxnRow>("大小", new GridLength(42), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
        ];
    }

    private Control BuildStatTable(string dim)
    {
        var palette = Ui.P;
        var title = dim switch
        {
            "app" => "应用",
            "host" => "域名",
            "status" => "处理结果",
            "method" => "方法",
            _ => "协议",
        };
        var columns = new List<UiColumn<StatRow>>
        {
            new("#", new GridLength(40), row => Ui.Text(row.Rank.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new(title, new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Label, 11, palette.Text, ellipsis: true)),
            new("请求数", new GridLength(64), row => Ui.Text(row.Count.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new("字节", new GridLength(84), row => Ui.Text($"{row.Bytes} B", 10.5, palette.Text, mono: true), Right: true),
            new("占比（按请求数）", new GridLength(196), row => Ui.PercentBar(row.Pct)),
        };
        return Ui.TableList(columns, _statRows, null, "当前筛选无数据", "统计分析按请求数占比排序；切换维度查看应用 / 域名 / 处理结果 / 协议。", 28);
    }

    private static Control CryptoCell(TxnRow row) =>
        row.CryptoKey == "other"
            ? Ui.Text("—", 10.5, Ui.P.Muted)
            : Ui.ProtoTag(row.CryptoLabel, row.CryptoKey);

    /// <summary>状态列：放行的 HTTP/1.x 报文显示响应状态码（≥400 标红），其余显示处理结论。</summary>
    private static Border StatusCell(TxnRow row) =>
        row.StatusKey == "pass" && row.HttpStatus is { } code
            ? Ui.ProtoTag(code.ToString(CultureInfo.InvariantCulture), code >= 400 ? "blocked" : "dec")
            : Ui.ProtoTag(row.StatusLabel, TrafficAnalysis.VerdictTagKey(row.StatusKey));

    private static StackPanel AddressCell(TxnRow row)
    {
        var stack = Ui.HStack(4);
        stack.Children.Add(Ui.Text(row.Host, 10.5, Ui.P.Text, mono: true));
        stack.Children.Add(Ui.Text(row.Path, 10.5, Ui.P.Muted));
        return stack;
    }

    private List<PacketRowDto> SourcePackets() =>
        IsApp ? _capture.Packets.ToList() : _library.PacketRows.ToList();

    private void OnViewSelected(string view) => SetView(view, DefaultTab(view));

    private void OnTabSelected(string tab)
    {
        _tab = tab;
        RefreshAll();
    }

    private string DefaultTab(string view) => view switch
    {
        "stats" => IsApp ? "app" : "host",
        _ => "all",
    };

    private void SetView(string view, string tab)
    {
        _view = view;
        _tab = tab;
        _viewBar.SetActive(view);
        _reqTable.IsVisible = view == "req";
        _groupTable.IsVisible = view == "group";
        _statHost.IsVisible = view == "stats";
        _blockTable.IsVisible = view == "block";
        _subBar.Root.IsVisible = view != "block";
        RefreshAll();
    }

    /// <summary>请求行右键菜单（§24）：复制 URL / 包号 / 查看详情 / 追踪流（有会话时）。</summary>
    private IReadOnlyList<(string Text, Action Invoke)> ReqMenu(TxnRow row)
    {
        var items = new List<(string Text, Action Invoke)>
        {
            ("复制 URL", () => { _ = _host.CopyAsync(string.Concat(row.Host, row.Path)); }),
            ("复制包号", () => { _ = _host.CopyAsync(row.Packet.Sequence.ToString(CultureInfo.InvariantCulture)); }),
            ("查看详情", () => SelectPacket(row.Packet)),
        };
        var sessionId = _mode == "app" ? _capture.SessionId : _library.CurrentSessionId;
        if (sessionId is { } id)
        {
            items.Add(("改包 / 封包…", () => _host.OpenModify(row.Packet.Id, row.Packet.Sequence, id, row.Packet.Flow)));
            items.Add(("在追踪流中查看", () => _host.OpenFollow(id)));
        }

        return items;
    }

    /// <summary>详情坞面板键（与四个视图一起注册，便于整体编排显隐）。</summary>
    private const string DockPanelKey = "dock";

    private string PanelId(string key) => $"workbench.{_mode}.{key}";

    private bool IsPanelVisible(string key)
    {
        foreach (var panel in _panels.Panels)
        {
            if (panel.Id == PanelId(key))
            {
                return panel.Visible;
            }
        }

        return true;
    }

    private void OnPanelsChanged(object? sender, EventArgs e) => ApplyPanelLayout();

    /// <summary>面板显隐 → 视图条页签与详情坞列宽（§26.3）；当前视图被隐藏时切到第一个可见视图。</summary>
    private void ApplyPanelLayout()
    {
        foreach (var (key, _) in _views)
        {
            _viewBar.SetVisible(key, IsPanelVisible(key));
        }

        var dockVisible = IsPanelVisible(DockPanelKey);
        _dock.Root.IsVisible = dockVisible;
        _dockSplitter.IsVisible = dockVisible;
        _dock.Root.Margin = dockVisible ? new Thickness(6, 0, 0, 0) : default;
        _body.ColumnDefinitions[2].Width = dockVisible ? new GridLength(_panels.DockWidth) : new GridLength(0);

        if (IsPanelVisible(_view))
        {
            return;
        }

        foreach (var (key, _) in _views)
        {
            if (IsPanelVisible(key))
            {
                SetView(key, DefaultTab(key));
                return;
            }
        }

        // 全部隐藏（配置中心已拒绝，这里兜底外部直接调服务）：强制回到请求列表。
        _viewBar.SetVisible("req", true);
        SetView("req", DefaultTab("req"));
    }

    private async Task ApplyExpressionAsync()
    {
        if (IsApp)
        {
            _capture.DisplayFilter = _filterBar.DisplayExpression;
            await _capture.ApplyDisplayFilterAsync().ConfigureAwait(true);
        }
        else
        {
            _library.FilterExpression = _filterBar.DisplayExpression;
            await _library.ApplyFilterAsync().ConfigureAwait(true);
        }
    }

    private void RefreshAll()
    {
        var previousDisplayed = DisplayedCount;
        var all = SourcePackets();
        _filterBar.Refresh(all);
        var filtered = TrafficAnalysis.ApplyFilter(all, _filterBar.Filter);
        DisplayedCount = filtered.Count;
        var processName = ProcessName;
        var ownerKey = OwnerKey;
        var rows = TrafficAnalysis.TxnRows(filtered, processName, ownerKey);
        _groups = TrafficAnalysis.TxnGroups(_mode, rows, processName, ownerKey);
        _viewBar.SetRight(IsApp
            ? $"已捕获 {all.Count.ToString(CultureInfo.InvariantCulture)} · 应用 {_groups.Count.ToString(CultureInfo.InvariantCulture)}"
            : $"已捕获 {all.Count.ToString(CultureInfo.InvariantCulture)} · 域名 {_groups.Count.ToString(CultureInfo.InvariantCulture)}");
        UpdateSubs(rows);
        UpdateBody(rows);
        // F299：一批行写入结束后显式冲刷——挂起的尾批不通知会让 ListBox 的 ItemCount 停留在旧值，
        // 点击行时 UpdateSelection 因 index >= ItemCount 被丢弃（表现为点行不选中、详情不联动）。
        _reqRows.Flush();
        _groupRows.Flush();
        _statRows.Flush();
        _blockRows.Flush();
        if (IsApp ? _capture.SelectedPacket is null : _library.CurrentPacketId is null)
        {
            _dock.ShowEmpty();
        }

        // 计数变化放在刷新末尾通知：此时表格行已冲刷，主窗口读到的行数与「已显示」一致。
        if (DisplayedCount != previousDisplayed)
        {
            DisplayedCountChanged?.Invoke();
        }
    }

    private void UpdateSubs(IReadOnlyList<TxnRow> rows)
    {
        if (_view == "block")
        {
            return;
        }

        var definitions = _view switch
        {
            "group" => IsApp ? AppGroupTabs : WebGroupTabs,
            "stats" => IsApp ? AppStatsTabs : WebStatsTabs,
            _ => IsApp ? AppReqTabs : WebReqTabs,
        };
        var items = new List<(string Key, string Label, int? Count)>(definitions.Length);
        foreach (var (key, label) in definitions)
        {
            int? count = _view switch
            {
                "req" => rows.Count(row => MatchesReqTab(key, row)),
                "group" => GroupCount(key),
                _ => null,
            };
            items.Add((key, label, count));
        }

        _subBar.SetItems(items, _tab);
    }

    private int GroupCount(string key) => key switch
    {
        "running" => _groups.Count(group => group.Running),
        "other" => _groups.Count(group => !group.Running),
        "dec" => _groups.Count(group => group.CryptoKey != "tunnel"),
        "tunnel" => _groups.Count(group => group.CryptoKey == "tunnel"),
        _ => _groups.Count,
    };

    private bool MatchesReqTab(string tab, TxnRow row)
    {
        if (tab == "all")
        {
            return true;
        }

        if (IsApp)
        {
            return tab switch
            {
                "http" => TrafficAnalysis.ProtoKeyOf(row.ProtoLabel) == "http",
                "https" => TrafficAnalysis.ProtoKeyOf(row.ProtoLabel) is "tls" or "quic",
                "ws" => row.ProtoLabel == "WebSocket",
                "blocked" => row.StatusKey == "blocked",
                "modified" => row.StatusKey == "modified",
                _ => true,
            };
        }

        return tab switch
        {
            "http1" => row.ProtoLabel == "HTTP/1.1",
            "http2" => row.ProtoLabel == "HTTP/2",
            "ws" => row.ProtoLabel == "WebSocket",
            "tunnel" => row.CryptoKey == "tunnel",
            "blocked" => row.StatusKey == "blocked",
            _ => true,
        };
    }

    private void UpdateBody(IReadOnlyList<TxnRow> rows)
    {
        switch (_view)
        {
            case "group":
                _groupRows.Clear();
                foreach (var group in _groups)
                {
                    var hit = _tab switch
                    {
                        "running" => group.Running,
                        "other" => !group.Running,
                        "dec" => group.CryptoKey != "tunnel",
                        "tunnel" => group.CryptoKey == "tunnel",
                        _ => true,
                    };
                    if (hit)
                    {
                        _groupRows.Add(group);
                    }
                }

                break;
            case "stats":
                if (_statDim != _tab)
                {
                    _statDim = _tab;
                    _statHost.Content = BuildStatTable(_tab);
                }

                ReplaceAll(_statRows, TrafficAnalysis.TxnStats(_tab, rows));
                break;
            case "block":
                ReplaceAll(_blockRows, TrafficAnalysis.TxnBlock(rows));
                break;
            default:
                SyncReqRows(rows.Where(row => MatchesReqTab(_tab, row)).ToList());
                break;
        }
    }

    private void SyncReqRows(List<TxnRow> next)
    {
        var prefix = true;
        for (var i = 0; i < _reqRows.Count && i < next.Count; i++)
        {
            if (_reqRows[i].Packet.Id != next[i].Packet.Id)
            {
                prefix = false;
                break;
            }
        }

        if (prefix && next.Count >= _reqRows.Count)
        {
            for (var i = _reqRows.Count; i < next.Count; i++)
            {
                _reqRows.Add(next[i]);
            }

            return;
        }

        ReplaceAll(_reqRows, next);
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
        _dock.ShowPacket(packet);
        _ = _host.RunSafeAsync(async () =>
        {
            if (IsApp)
            {
                _capture.SelectedPacket = packet;
                await _capture.InspectSelectedAsync().ConfigureAwait(true);
                if (ReferenceEquals(_dock.Current, packet) && _capture.StatusText.StartsWith("失败", StringComparison.Ordinal))
                {
                    _dock.SetDetail(_capture.StatusText);
                }
            }
            else
            {
                await _library.InspectPacketAsync(packet.Id).ConfigureAwait(true);
                if (ReferenceEquals(_dock.Current, packet) && _library.StatusText.StartsWith("失败", StringComparison.Ordinal))
                {
                    _dock.SetDetail(_library.StatusText);
                }
            }
        });
    }

    private void OnCapturePacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureViewModel.DetailText))
        {
            if (_capture.SelectedPacket is { } selected && ReferenceEquals(_dock.Current, selected))
            {
                _dock.SetDetail(_capture.DetailText);
            }

            return;
        }

        if (e.PropertyName is nameof(CaptureViewModel.SelectedApp) or nameof(CaptureViewModel.IsCapturing) or nameof(CaptureViewModel.StatisticsText) or nameof(CaptureViewModel.SelectedMode))
        {
            ScheduleRefresh();
        }
    }

    private void OnLibraryPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.DetailText))
        {
            if (_dock.Current is { } current && _library.CurrentPacketId == current.Id)
            {
                _dock.SetDetail(_library.DetailText);
            }

            return;
        }

        if (e.PropertyName is nameof(MainViewModel.SelectedSession) or nameof(MainViewModel.CurrentSessionId))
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
