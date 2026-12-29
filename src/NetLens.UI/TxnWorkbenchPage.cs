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
/// 应用 / Web 抓包工作台（原型 <c>renderTxnWs</c> §29.13 / FatbeansCreater · Reqable 布局）：
/// 左侧 136px 分组导航卡片（请求分类 / 会话 / 统计分析 / 拦截改写）+ 主卡片（过滤表达式查询行 + 请求列表 / 批量解码 +
/// 分页脚 + 底部请求详情面板 + 列表筛选条）+ 可收起右侧功能坞（由外壳承载）。
/// 应用通道读实时应用抓包（<see cref="CaptureViewModel"/>），Web 通道读导入会话（<see cref="MainViewModel"/> 的当前会话包）；
/// 视图数据全部由 <see cref="TrafficAnalysis"/> 纯函数派生，未解析字段按 CH25 显示「—」，不伪造方法 / 路径。
/// </summary>
internal sealed class TxnWorkbenchPage
{
    private const int PageSize = 200;

    private static readonly (string Label, string Expr)[] AppQuickChips =
    [
        ("GET", "method == GET"),
        ("POST", "method == POST"),
        ("HTTPS", "https"),
        ("WS", "ws"),
        ("已拦截", "status == blocked"),
        ("已修改", "status == modified"),
    ];

    private static readonly (string Label, string Expr)[] WebQuickChips =
    [
        ("HTTP/1.1", "http1"),
        ("HTTP/2", "http2"),
        ("WS", "ws"),
        ("隧道", "tunnel"),
        ("已拦截", "status == blocked"),
    ];

    private static readonly IReadOnlyList<NavGroup> AppNav =
    [
        new("请求分类", [
            new NavItem("req", "all", "全部请求"),
            new NavItem("req", "http", "HTTP"),
            new NavItem("req", "https", "HTTPS"),
            new NavItem("req", "ws", "WebSocket"),
            new NavItem("req", "blocked", "已拦截"),
            new NavItem("req", "modified", "已修改"),
        ]),
        new("应用会话", [
            new NavItem("group", "all", "全部应用"),
            new NavItem("group", "running", "运行中"),
            new NavItem("group", "other", "其他应用"),
        ]),
        new("统计分析", [
            new NavItem("stats", "app", "按应用"),
            new NavItem("stats", "host", "按域名"),
            new NavItem("stats", "status", "按处理结果"),
            new NavItem("stats", "proto", "按协议"),
        ]),
        new("拦截改写", [
            new NavItem("block", "all", "拦截改写队列"),
        ]),
    ];

    private static readonly IReadOnlyList<NavGroup> WebNav =
    [
        new("请求分类", [
            new NavItem("req", "all", "全部请求"),
            new NavItem("req", "http1", "HTTP/1.1"),
            new NavItem("req", "http2", "HTTP/2"),
            new NavItem("req", "ws", "WebSocket"),
            new NavItem("req", "tunnel", "隧道"),
            new NavItem("req", "blocked", "已拦截"),
        ]),
        new("域名会话", [
            new NavItem("group", "all", "全部域名"),
            new NavItem("group", "dec", "已解密"),
            new NavItem("group", "tunnel", "隧道"),
        ]),
        new("统计分析", [
            new NavItem("stats", "host", "按域名"),
            new NavItem("stats", "status", "按处理结果"),
            new NavItem("stats", "method", "按方法"),
            new NavItem("stats", "proto", "按协议"),
        ]),
        new("断点改写", [
            new NavItem("block", "all", "断点改写队列"),
        ]),
    ];

    private static readonly (string Key, string Label)[] Views =
    [
        ("req", "请求列表"),
        ("group", "应用会话"),
        ("stats", "统计分析"),
        ("block", "拦截改写"),
    ];

    private readonly string _mode;
    private readonly CaptureViewModel _capture;
    private readonly MainViewModel _library;
    private readonly MainWindow _host;
    private readonly IUiDispatcher _dispatcher;
    private readonly IPanelService _panels;
    private readonly string _panelRegion;
    private readonly DetailDock _dock;
    private readonly FilterBar _filterBar;
    private readonly GroupNav _nav;
    private readonly PagerBar _pager;
    private readonly ShellToolButton _inspectButton;
    private readonly ShellToolButton _batchButton;
    private readonly Border _inspectHost;
    private readonly Border _listFilter;
    private readonly TextBlock _listFilterChip;
    private readonly TextBlock _listFilterSelected;
    private readonly TextBlock _footNote;
    // F299：事务工作台的请求/分组/统计/阻塞表随抓包实时刷新，改用批量集合合并通知。
    private readonly BatchObservableCollection<TxnRow> _reqRows = [];
    private readonly BatchObservableCollection<TxnGroupRow> _groupRows = [];
    private readonly BatchObservableCollection<StatRow> _statRows = [];
    private readonly BatchObservableCollection<TxnRow> _blockRows = [];
    private readonly BatchObservableCollection<BatchRow> _batchRows = [];
    private readonly Control _reqTable;
    private readonly Control _groupTable;
    private readonly ContentControl _statHost = new();
    private readonly Control _blockTable;
    private readonly Control _batchTable;
    private readonly Grid _body;
    private readonly Control _dockSplitter;
    private readonly Grid _tableHost;
    private IReadOnlyList<TxnGroupRow> _groups = [];
    private string _view = "req";
    private string _tab = "all";
    private string _statDim = string.Empty;
    private bool _inspectOpen = true;
    private bool _batch;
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
        foreach (var (key, label) in Views)
        {
            _panels.Register(new UiPanelDescriptor(PanelId(key), app || key != "block" ? label : "断点改写", _panelRegion));
        }

        _panels.Register(new UiPanelDescriptor(PanelId(DockPanelKey), "详情坞", _panelRegion));
        _panels.Changed += OnPanelsChanged;

        _filterBar = new FilterBar(
            app
                ? "过滤表达式：method == POST · host contains api.weixin.qq.com · status == blocked · pid == 7312 …"
                : "过滤表达式：http2 · host contains api.weixin.qq.com · method == GET · tunnel …",
            app ? AppQuickChips : WebQuickChips);
        _pager = new PagerBar(OnPageChanged);
        _nav = new GroupNav(app ? AppNav : WebNav, _view, _tab, OnNavSelected);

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
        _batchTable = Ui.TableList(
            BuildBatchColumns(),
            _batchRows,
            null,
            "暂无可解码的包",
            "批量解码只处理当前通道的封包（取前 2 条预览 Hex）；逐字节核对请选中行后在底部详情面板查看。",
            28);

        _tableHost = new Grid();
        _tableHost.Children.Add(_reqTable);
        _tableHost.Children.Add(_groupTable);
        _tableHost.Children.Add(_statHost);
        _tableHost.Children.Add(_blockTable);
        _tableHost.Children.Add(_batchTable);

        _footNote = Ui.Text(string.Empty, 10.5, Ui.P.Muted);
        _footNote.VerticalAlignment = VerticalAlignment.Center;
        _inspectButton = new ShellToolButton("详情面板", "cube", ToggleInspect, on: _inspectOpen);
        ToolTip.SetTip(_inspectButton.Root, "显示 / 收起底部请求详情面板");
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

        _batchButton = new ShellToolButton("批量解码", "cube", ToggleBatch, on: false);
        ToolTip.SetTip(_batchButton.Root, "批量解码：展示封包 Hex 预览");
        var toolButton = new ShellToolButton("工具", "sliders", () => _host.ToggleDock());
        ToolTip.SetTip(toolButton.Root, "打开 / 收起右侧工具面板（功能坞）");
        _filterBar.AddRightExtra(_batchButton.Root);
        _filterBar.AddRightExtra(toolButton.Root);

        _inspectHost = new Border
        {
            Child = _dock.Root,
            Margin = new Thickness(8, 4, 8, 8),
            Height = 236,
            IsVisible = _inspectOpen,
        };
        _dock.Root.Margin = default;

        _listFilterChip = Ui.Text(string.Empty, 10, Ui.P.AccentText, mono: true, ellipsis: true);
        _listFilterSelected = Ui.Text("已选中 0 字节", 10, Ui.P.Muted);
        var clearFilter = Ui.Clickable(
            Ui.Text("清空", 10, Ui.P.Muted),
            () =>
            {
                if (string.IsNullOrEmpty(_filterBar.DisplayExpression))
                {
                    return;
                }

                _filterBar.DisplayExpression = string.Empty;
                _ = _host.RunSafeAsync(ApplyExpressionAsync);
            },
            radius: 4,
            padding: new Thickness(6, 2, 6, 2));
        var chipRow = Ui.HStack(6);
        chipRow.Children.Add(Ui.Text("列表筛选", 10, Ui.P.Muted, FontWeight.SemiBold));
        chipRow.Children.Add(new Border
        {
            Height = 20,
            Padding = new Thickness(7, 0, 7, 0),
            CornerRadius = new CornerRadius(999),
            Background = Ui.P.AccentSoft,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _listFilterChip,
        });
        chipRow.Children.Add(clearFilter);
        _listFilter = new Border
        {
            Background = Ui.P.SurfaceAlt,
            BorderBrush = Ui.P.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 5, 10, 5),
            IsVisible = false,
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { chipRow, _listFilterSelected },
            },
        };
        Grid.SetColumn(_listFilterSelected, 1);

        var mainCard = new Border
        {
            Background = Ui.P.Surface,
            BorderBrush = Ui.P.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto"),
                Children = { _filterBar.Root, _tableHost, foot, _inspectHost, _listFilter },
            },
        };
        Grid.SetRow(_tableHost, 1);
        Grid.SetRow(foot, 2);
        Grid.SetRow(_inspectHost, 3);
        Grid.SetRow(_listFilter, 4);

        _dockSplitter = new Border { Width = 0, IsVisible = false };
        _body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(10, 8, 10, 8),
        };
        _body.Children.Add(_nav.Root);
        Grid.SetColumn(mainCard, 1);
        _body.Children.Add(mainCard);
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

        _filterBar.ExpressionApplied += () => _ = _host.RunSafeAsync(ApplyExpressionAsync);
        SetView("req", "all");
        ApplyPanelLayout();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>本通道的查询行控件（查询行已内嵌在工作台主卡片，保留属性供外部只读引用）。</summary>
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

    /// <summary>切换底部请求详情面板显隐（分页脚「详情面板」/ 命令面板共用）。</summary>
    public void ToggleInspect() => SetInspect(!_inspectOpen);

    /// <summary>设置底部请求详情面板显隐。</summary>
    /// <param name="open">是否展开。</param>
    public void SetInspect(bool open)
    {
        _inspectOpen = open;
        _inspectHost.IsVisible = open && _view == "req" && !_batch;
        _inspectButton.SetOn(open);
    }

    /// <summary>切换批量解码视图（查询行「批量解码」/ 命令面板共用）。</summary>
    public void ToggleBatch() => SetBatch(!_batch);

    /// <summary>程序化切换视图分类（命令面板 / 测试用）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="tab">分类键。</param>
    public void ShowView(string view, string tab) => SetView(view, tab);

    private static IReadOnlyList<UiColumn<TxnRow>> BuildAppReqColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("序号", new GridLength(44), row => Ui.Text(row.Packet.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(84), row => Ui.Text(row.ProcessName, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(46), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(64), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("访问地址", new GridLength(1, GridUnitType.Star), AddressCell),
            new UiColumn<TxnRow>("状态", new GridLength(62), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(44), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("归属", new GridLength(52), row => Ui.OwnerTag(row.OwnerLabel, row.OwnerKey)),
            new UiColumn<TxnRow>("备注", new GridLength(40), row => Ui.Text(row.StatusKey switch
            {
                "blocked" => "拦截",
                "modified" => "改写",
                "sent" => "发送",
                _ => string.Empty,
            }, 10, palette.Muted)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnRow>> BuildWebReqColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("序号", new GridLength(44), row => Ui.Text(row.Packet.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(80), row => Ui.Text(row.ProcessName, 11, palette.Text, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(46), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(64), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("访问地址", new GridLength(1, GridUnitType.Star), AddressCell),
            new UiColumn<TxnRow>("状态", new GridLength(62), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(44), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("加密", new GridLength(56), row => CryptoCell(row)),
            new UiColumn<TxnRow>("备注", new GridLength(40), row => Ui.Text(row.StatusKey switch
            {
                "blocked" => "拦截",
                "modified" => "改写",
                "sent" => "发送",
                _ => string.Empty,
            }, 10, palette.Muted)),
        ];
    }

    private static IReadOnlyList<UiColumn<BatchRow>> BuildBatchColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<BatchRow>("包", new GridLength(56), row => Ui.Text(row.Sequence, 10.5, palette.Text, mono: true)),
            new UiColumn<BatchRow>("协议", new GridLength(80), row => Ui.Text(row.Proto, 10.5, palette.Muted, mono: true)),
            new UiColumn<BatchRow>("Hex 预览", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Hex, 10, palette.Muted, mono: true, ellipsis: true)),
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
        var host = Ui.Text(row.Host, 10.5, Ui.P.Text, FontWeight.SemiBold, ellipsis: true);
        stack.Children.Add(host);
        stack.Children.Add(Ui.Text(row.Path, 10.5, Ui.P.Muted, ellipsis: true));
        return stack;
    }

    private List<PacketRowDto> SourcePackets() =>
        IsApp ? _capture.Packets.ToList() : _library.PacketRows.ToList();

    private void OnNavSelected(string view, string tab) => SetView(view, tab);

    private void OnPageChanged(int page)
    {
        if (_view == "req" && !_batch)
        {
            RefreshAll();
        }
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
        _batch = false;
        _batchButton.SetOn(false);
        _nav.SetActive(view, tab);
        _reqTable.IsVisible = view == "req" && !_batch;
        _groupTable.IsVisible = view == "group";
        _statHost.IsVisible = view == "stats";
        _blockTable.IsVisible = view == "block";
        _batchTable.IsVisible = _batch;
        _pager.Root.IsVisible = view == "req" && !_batch;
        _footNote.IsVisible = !(view == "req" && !_batch);
        _inspectHost.IsVisible = _inspectOpen && view == "req" && !_batch;
        RefreshAll();
    }

    private void SetBatch(bool on)
    {
        _batch = on;
        _batchButton.SetOn(on);
        _reqTable.IsVisible = !on && _view == "req";
        _groupTable.IsVisible = !on && _view == "group";
        _statHost.IsVisible = !on && _view == "stats";
        _blockTable.IsVisible = !on && _view == "block";
        _batchTable.IsVisible = on;
        _pager.Root.IsVisible = !on && _view == "req";
        _footNote.IsVisible = on || _view != "req";
        _inspectHost.IsVisible = !on && _inspectOpen && _view == "req";
        if (on)
        {
            _footNote.Text = "共 0 条可解码 · 仅处理当前通道封包 · 单行失败只在该行标注";
            _ = _host.RunSafeAsync(LoadBatchAsync);
        }
        else
        {
            RefreshAll();
        }
    }

    private async Task LoadBatchAsync()
    {
        _batchRows.Clear();
        var packets = SourcePackets().Take(2).ToList();
        foreach (var packet in packets)
        {
            string preview;
            try
            {
                var hex = IsApp
                    ? await _capture.LoadPacketHexAsync(packet.Id, 48, ByteViewSource.RawFrame, 0).ConfigureAwait(true)
                    : await _library.LoadPacketHexAsync(packet.Id, 48, ByteViewSource.RawFrame, 0).ConfigureAwait(true);
                if (hex is null)
                {
                    preview = "（无字节数据）";
                }
                else
                {
                    var parts = hex.Hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    preview = string.Join(' ', parts.Take(24)) + (parts.Length > 24 ? " …" : string.Empty);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                preview = $"（读取失败：{ex.Message}）";
            }

            _batchRows.Add(new BatchRow(
                $"#{packet.Sequence.ToString(CultureInfo.InvariantCulture)}",
                TrafficAnalysis.ProtoLabel(packet),
                preview));
        }

        _batchRows.Flush();
        _footNote.Text = $"共 {_batchRows.Count.ToString(CultureInfo.InvariantCulture)} 条可解码 · 仅处理当前通道封包 · 单行失败只在该行标注";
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

    /// <summary>面板显隐 → 导航条目与详情坞显隐（§26.3）；当前视图被隐藏时切到请求列表。</summary>
    private void ApplyPanelLayout()
    {
        foreach (var (key, _) in Views)
        {
            _nav.SetViewVisible(key, IsPanelVisible(key));
        }

        var dockVisible = IsPanelVisible(DockPanelKey);
        _dockSplitter.IsVisible = false;
        _inspectHost.IsVisible = dockVisible && _inspectOpen && _view == "req" && !_batch;

        if (IsPanelVisible(_view))
        {
            return;
        }

        foreach (var (key, _) in Views)
        {
            if (IsPanelVisible(key))
            {
                SetView(key, DefaultTab(key));
                return;
            }
        }

        // 全部隐藏（配置中心已拒绝，这里兜底外部直接调服务）：强制回到请求列表。
        _nav.SetViewVisible("req", true);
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

        UpdateListFilter();
    }

    private void UpdateListFilter()
    {
        var expr = _filterBar.DisplayExpression.Trim();
        _listFilter.IsVisible = expr.Length > 0 && _view == "req" && !_batch;
        _listFilterChip.Text = expr;
        var selected = SelectedPacket;
        _listFilterSelected.Text = $"已选中 {((selected?.CapturedLength ?? 0)).ToString(CultureInfo.InvariantCulture)} 字节";
    }

    private void RefreshAll()
    {
        var previousDisplayed = DisplayedCount;
        var all = SourcePackets();
        _filterBar.Refresh(all);
        var filtered = TrafficAnalysis.ApplyFilter(all, _filterBar.Filter);
        DisplayedCount = filtered.Count;
        _filterBar.SetCount(filtered.Count);
        var processName = ProcessName;
        var ownerKey = OwnerKey;
        var rows = TrafficAnalysis.TxnRows(filtered, processName, ownerKey);
        _groups = TrafficAnalysis.TxnGroups(_mode, rows, processName, ownerKey);
        UpdateNavCounts(rows);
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

        UpdateListFilter();
        // 计数变化放在刷新末尾通知：此时表格行已冲刷，主窗口读到的行数与「已显示」一致。
        if (DisplayedCount != previousDisplayed)
        {
            DisplayedCountChanged?.Invoke();
        }
    }

    private void UpdateNavCounts(IReadOnlyList<TxnRow> rows)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var groups = IsApp ? AppNav : WebNav;
        foreach (var group in groups)
        {
            foreach (var item in group.Items)
            {
                counts[item.Key] = item.View switch
                {
                    "req" => rows.Count(row => MatchesReqTab(item.Tab, row)),
                    "group" => GroupCount(item.Tab),
                    "stats" => TrafficAnalysis.TxnStats(item.Tab, rows).Count,
                    "block" => TrafficAnalysis.TxnBlock(rows).Count,
                    _ => 0,
                };
            }
        }

        _nav.SetCounts(counts);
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

                _footNote.Text = $"共 {_groupRows.Count.ToString(CultureInfo.InvariantCulture)} 条{(IsApp ? "应用" : "域名")}会话 · 聚合键 = {(IsApp ? "进程 PID / 归属" : "主机名（域名）")}";
                break;
            case "stats":
                if (_statDim != _tab)
                {
                    _statDim = _tab;
                    _statHost.Content = BuildStatTable(_tab);
                }

                var stats = TrafficAnalysis.TxnStats(_tab, rows);
                ReplaceAll(_statRows, stats);
                _footNote.Text = $"共 {stats.Count.ToString(CultureInfo.InvariantCulture)} 项统计 · 占比按请求数计算 · 合计恒等于全量";
                break;
            case "block":
                var block = TrafficAnalysis.TxnBlock(rows);
                ReplaceAll(_blockRows, block);
                _footNote.Text = $"共 {block.Count.ToString(CultureInfo.InvariantCulture)} 条待处理记录 · 只列非「放行」事务";
                break;
            default:
                var matched = rows.Where(row => MatchesReqTab(_tab, row)).ToList();
                _pager.SetTotal(matched.Count, PageSize);
                var (start, end) = _pager.Slice(matched.Count);
                SyncReqRows(matched.Skip(start).Take(end - start).ToList());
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
        if (!_inspectOpen)
        {
            SetInspect(true);
        }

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

    private sealed record BatchRow(string Sequence, string Proto, string Hex);
}
