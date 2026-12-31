namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 应用 / Web 抓包工作台视图模型（原型 <c>renderTxnWs</c> §29.13 / FatbeansCreater · Reqable 布局）：
/// 分组导航（请求分类 / 会话 / 统计分析 / 拦截改写 + 计数）、过滤表达式查询行、请求 / 分组 / 统计 / 拦截四表投影、
/// 分页、批量解码、底部请求详情面板、列表筛选条与面板显隐布局（§26.3）。
/// 应用通道读实时抓包（<see cref="CaptureViewModel"/>），Web 通道读导入会话（<see cref="MainViewModel"/> 的当前会话包）；
/// 数据全部由 <see cref="TrafficAnalysis"/> 纯函数派生，未解析字段按 CH25 显示「—」，不伪造方法 / 路径。
/// </summary>
internal sealed class TxnWorkbenchViewModel : ObservableObject, IDisposable
{
    /// <summary>每页条数。</summary>
    public const int PageSize = 200;

    private const string DockPanelKey = "dock";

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
    private readonly IUiDispatcher _dispatcher;
    private readonly IPanelService _panels;
    private readonly PacketFilter _filter = new();
    private TxnFilter _txnFilter = TxnFilter.Empty;
    private bool _captureFilterApplied;
    private bool _libraryFilterApplied;
    private readonly BatchObservableCollection<TxnRow> _reqRows = [];
    private readonly BatchObservableCollection<TxnGroupRow> _groupRows = [];
    private readonly BatchObservableCollection<StatRow> _statRows = [];
    private readonly BatchObservableCollection<TxnRow> _blockRows = [];
    private readonly BatchObservableCollection<BatchRow> _batchRows = [];
    private IReadOnlyList<TxnGroupRow> _groups = [];
    private string _view = "req";
    private string _tab = "all";
    private string _statDim = string.Empty;
    private bool _inspectOpen = true;
    private bool _batch;
    private bool _posted;
    private bool _disposed;
    private bool _dockVisible = true;
    private PacketRowDto? _selectedPacket;
    private int _displayedCount;
    private string _footNote = string.Empty;
    private IReadOnlyDictionary<string, int> _counts = new Dictionary<string, int>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, bool> _viewVisibility = new Dictionary<string, bool>(StringComparer.Ordinal);

    /// <summary>构建应用 / Web 工作台视图模型并注册面板。</summary>
    /// <param name="mode">通道：<c>app</c> 或 <c>web</c>。</param>
    /// <param name="capture">实时抓包视图模型（应用通道数据源）。</param>
    /// <param name="library">会话与包视图模型（Web 通道数据源）。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    /// <param name="panels">面板注册与显隐（§26.3 工作台面板框架）。</param>
    public TxnWorkbenchViewModel(
        string mode,
        CaptureViewModel capture,
        MainViewModel library,
        IUiDispatcher dispatcher,
        IPanelService panels)
    {
        ArgumentException.ThrowIfNullOrEmpty(mode);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(panels);
        _mode = mode;
        _capture = capture;
        _library = library;
        _dispatcher = dispatcher;
        _panels = panels;
        var app = IsApp;
        FilterBar = new FilterBarViewModel(
            app
                ? "过滤表达式：method == POST · host contains api.weixin.qq.com · status == blocked · pid == 7312 …"
                : "过滤表达式：http2 · host contains api.weixin.qq.com · method == GET · tunnel …",
            app ? AppQuickChips : WebQuickChips,
            ApplyExpressionAsync);
        Pager = new PagerViewModel(PageSize);
        Pager.PageChanged += OnPageChanged;
        ToggleInspectCommand = new RelayCommand(ToggleInspect);
        ToggleBatchCommand = new RelayCommand(ToggleBatch);
        ClearListFilterCommand = new AsyncCommand(ClearListFilterAsync);

        // §26.3 W1：面板显式注册（禁止反射扫描）；注册后由配置中心控制显隐，切换逻辑只在 ApplyPanelLayout。
        foreach (var (key, label) in Views)
        {
            _panels.Register(new UiPanelDescriptor(PanelId(key), app || key != "block" ? label : "断点改写", PanelRegion));
        }

        _panels.Register(new UiPanelDescriptor(PanelId(DockPanelKey), "详情坞", PanelRegion));
        _panels.Changed += OnPanelsChanged;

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

        ApplyPanelLayout();
        Refresh();
    }

    /// <summary>通道：<c>app</c> 或 <c>web</c>。</summary>
    public string Mode => _mode;

    /// <summary>是否应用通道。</summary>
    public bool IsApp => _mode == "app";

    /// <summary>过滤表达式查询行视图模型。</summary>
    public FilterBarViewModel FilterBar { get; }

    /// <summary>分页脚视图模型。</summary>
    public PagerViewModel Pager { get; }

    /// <summary>「详情面板」显隐命令。</summary>
    public RelayCommand ToggleInspectCommand { get; }

    /// <summary>「批量解码」切换命令。</summary>
    public RelayCommand ToggleBatchCommand { get; }

    /// <summary>清空列表筛选表达式命令（列表筛选条「清空」）。</summary>
    public AsyncCommand ClearListFilterCommand { get; }

    /// <summary>分组导航定义（应用 / Web 两套，原型 <c>TXN_NAV</c>）。</summary>
    public IReadOnlyList<NavGroup> Navigation => IsApp ? AppNav : WebNav;

    /// <summary>请求表行（当前页切片）。</summary>
    public BatchObservableCollection<TxnRow> ReqRows => _reqRows;

    /// <summary>会话（应用 / 域名）分组表行。</summary>
    public BatchObservableCollection<TxnGroupRow> GroupRows => _groupRows;

    /// <summary>统计表行。</summary>
    public BatchObservableCollection<StatRow> StatRows => _statRows;

    /// <summary>拦截改写队列表行。</summary>
    public BatchObservableCollection<TxnRow> BlockRows => _blockRows;

    /// <summary>批量解码表行（封包 Hex 预览）。</summary>
    public BatchObservableCollection<BatchRow> BatchRows => _batchRows;

    /// <summary>当前视图键（req / group / stats / block）。</summary>
    public string View => _view;

    /// <summary>当前分类键。</summary>
    public string Tab => _tab;

    /// <summary>是否批量解码模式。</summary>
    public bool Batch => _batch;

    /// <summary>底部请求详情面板是否展开（用户意图；实际显隐见 <see cref="ShowInspect"/>）。</summary>
    public bool InspectOpen => _inspectOpen;

    /// <summary>是否显示请求表。</summary>
    public bool ShowReqTable => _view == "req" && !_batch;

    /// <summary>是否显示会话分组表。</summary>
    public bool ShowGroupTable => _view == "group" && !_batch;

    /// <summary>是否显示统计表。</summary>
    public bool ShowStatTable => _view == "stats" && !_batch;

    /// <summary>是否显示拦截改写队列表。</summary>
    public bool ShowBlockTable => _view == "block" && !_batch;

    /// <summary>是否显示批量解码表。</summary>
    public bool ShowBatchTable => _batch;

    /// <summary>是否显示分页脚。</summary>
    public bool ShowPager => _view == "req" && !_batch;

    /// <summary>是否显示分页脚左侧说明（批量解码 / 非请求视图）。</summary>
    public bool ShowFootNote => _batch || _view != "req";

    /// <summary>底部请求详情面板是否实际可见（请求视图 + 已展开 + 非批量解码 + 面板未隐藏）。</summary>
    public bool ShowInspect => _dockVisible && _inspectOpen && _view == "req" && !_batch;

    /// <summary>列表筛选条是否可见（表达式生效 + 请求视图 + 非批量解码）。</summary>
    public bool ListFilterVisible => FilterBar.Expression.Trim().Length > 0 && _view == "req" && !_batch;

    /// <summary>列表筛选条展示的当前表达式。</summary>
    public string ListFilterExpression => FilterBar.Expression.Trim();

    /// <summary>列表筛选条右侧「已选中 N 字节」。</summary>
    public string ListFilterSelectedText => $"已选中 {(_selectedPacket?.CapturedLength ?? 0).ToString(CultureInfo.InvariantCulture)} 字节";

    /// <summary>统计维度键（视图据此构建统计表列）。</summary>
    public string StatDimension => _statDim;

    /// <summary>筛选后显示的请求数（状态栏「已显示」）。</summary>
    public int DisplayedCount => _displayedCount;

    /// <summary>分页脚左侧说明文本。</summary>
    public string FootNote => _footNote;

    /// <summary>各导航条目计数（键为 <see cref="NavItem.Key"/>）。</summary>
    public IReadOnlyDictionary<string, int> Counts => _counts;

    /// <summary>各视图是否可见（配置中心面板开关；键为视图键 req / group / stats / block）。</summary>
    public IReadOnlyDictionary<string, bool> ViewVisibility => _viewVisibility;

    /// <summary>当前选中的包（请求 / 分组 / 拦截视图点击行后联动详情面板；无选中为 <c>null</c>）。</summary>
    public PacketRowDto? SelectedPacket => _selectedPacket;

    /// <summary>当前选中包的协议树文本（详情面板展示）。</summary>
    public string DetailText => IsApp ? _capture.DetailText : _library.DetailText;

    /// <summary>当前选中包的结构化详情（详情面板折叠树用）。</summary>
    public PacketDetailDto? DetailDto => IsApp ? _capture.DetailDto : _library.LastInspectedDetail;

    /// <summary>选中包（视图请求在详情面板展示该包）。</summary>
    public event Action<PacketRowDto>? PacketSelected;

    /// <summary>选中已清空（切换通道 / 重新过滤后，详情面板回到空态）。</summary>
    public event Action? SelectionCleared;

    /// <summary>协议树读取失败（详情面板展示失败原因）。</summary>
    public event Action<string>? DetailFailed;

    /// <summary>选区备注在任一页面增删（按通道转发应用事件；详情坞据此增量刷新）。</summary>
    public event EventHandler<NoteChanged>? NotesChanged
    {
        add
        {
            if (IsApp)
            {
                _capture.NotesChanged += value;
            }
            else
            {
                _library.NotesChanged += value;
            }
        }

        remove
        {
            if (IsApp)
            {
                _capture.NotesChanged -= value;
            }
            else
            {
                _library.NotesChanged -= value;
            }
        }
    }

    /// <summary>按包 ID 与字节来源读取字节（详情坞字节视图用）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="offset">窗口起点偏移。</param>
    public Task<PacketHexDto?> LoadPacketHexAsync(long packetId, ByteViewSource source, int offset) =>
        IsApp
            ? _capture.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset)
            : _library.LoadPacketHexAsync(packetId, HexDumpFormatter.MaxBytes, source, offset);

    /// <summary>按包 ID 与字节来源读取选区备注（详情坞用）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    public Task<IReadOnlyList<PacketNote>> LoadPacketNotesAsync(long packetId, ByteViewSource source) =>
        IsApp
            ? _capture.LoadPacketNotesAsync(packetId, source)
            : _library.LoadPacketNotesAsync(packetId, source);

    /// <summary>保存选区备注（详情坞用）；成功返回 <c>null</c>，失败返回原因。</summary>
    /// <param name="anchor">选区锚点。</param>
    /// <param name="text">备注文本。</param>
    public Task<string?> AddPacketNoteAsync(NoteAnchor anchor, string text) =>
        IsApp
            ? _capture.AddPacketNoteAsync(anchor, text)
            : _library.AddPacketNoteAsync(anchor, text);

    /// <summary>删除选区备注（详情坞用）；成功返回 <c>null</c>，失败返回原因。</summary>
    /// <param name="note">要删除的备注。</param>
    public Task<string?> RemovePacketNoteAsync(PacketNote note) =>
        IsApp
            ? _capture.RemovePacketNoteAsync(note)
            : _library.RemovePacketNoteAsync(note);

    /// <summary>切换视图与分类（导航点击 / 命令面板 / 测试用）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="tab">分类键。</param>
    public void SelectView(string view, string tab)
    {
        _view = view;
        _tab = tab;
        _batch = false;
        RaiseLayoutState();
        Refresh();
    }

    /// <summary>切换底部请求详情面板显隐（分页脚「详情面板」/ 命令面板共用）。</summary>
    public void ToggleInspect() => SetInspect(!_inspectOpen);

    /// <summary>设置底部请求详情面板显隐。</summary>
    /// <param name="open">是否展开。</param>
    public void SetInspect(bool open)
    {
        if (_inspectOpen == open)
        {
            return;
        }

        _inspectOpen = open;
        RaiseLayoutState();
    }

    /// <summary>切换批量解码视图（查询行「批量解码」/ 命令面板共用）。</summary>
    public void ToggleBatch() => SetBatch(!_batch);

    /// <summary>设置批量解码模式；开启时读取前 2 个封包的 Hex 预览。</summary>
    /// <param name="on">是否开启。</param>
    public void SetBatch(bool on)
    {
        if (_batch == on)
        {
            return;
        }

        _batch = on;
        RaiseLayoutState();
        if (on)
        {
            SetFootNote("共 0 条可解码 · 仅处理当前通道封包 · 单行失败只在该行标注");
            _ = LoadBatchAsync();
        }
        else
        {
            Refresh();
        }
    }

    /// <summary>选中包：写入数据源、通知视图在详情面板展示并触发协议树读取；面板收起时自动展开。</summary>
    /// <param name="packet">包 DTO。</param>
    public void SelectPacket(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        _selectedPacket = packet;
        PacketSelected?.Invoke(packet);
        SetInspect(true);
        OnPropertyChanged(nameof(SelectedPacket));
        OnPropertyChanged(nameof(ListFilterSelectedText));
        _ = RunSelectionAsync(packet);
    }

    /// <summary>当前数据源对应的会话 ID（应用通道取抓包会话，Web 通道取会话库当前会话；无会话为 <c>null</c>）。</summary>
    public long? ActiveSessionId => IsApp ? _capture.SessionId : _library.CurrentSessionId;

    /// <summary>按当前数据源重算过滤、计数、四张表、分页与列表筛选条（幂等）。</summary>
    public void Refresh()
    {
        var previousDisplayed = _displayedCount;
        var all = SourcePackets();
        var filtered = TrafficAnalysis.ApplyFilter(all, _filter);
        var processName = ProcessName;
        var ownerKey = OwnerKey;
        var rows = TrafficAnalysis.TxnRows(filtered, processName, ownerKey);
        if (!_txnFilter.IsEmpty)
        {
            rows = _txnFilter.Apply(rows);
        }

        _displayedCount = rows.Count;
        FilterBar.SetCount(rows.Count);
        _groups = TrafficAnalysis.TxnGroups(_mode, rows, processName, ownerKey);
        _counts = BuildCounts(rows);
        OnPropertyChanged(nameof(Counts));
        UpdateBody(rows);
        // F299：一批行写入结束后显式冲刷——挂起的尾批不通知会让 ListBox 的 ItemCount 停留在旧值，
        // 点击行时 UpdateSelection 因 index >= ItemCount 被丢弃（表现为点行不选中、详情不联动）。
        _reqRows.Flush();
        _groupRows.Flush();
        _statRows.Flush();
        _blockRows.Flush();
        var noSelection = IsApp ? _capture.SelectedPacket is null : _library.CurrentPacketId is null;
        if (noSelection)
        {
            _selectedPacket = null;
            SelectionCleared?.Invoke();
        }

        OnPropertyChanged(nameof(SelectedPacket));
        UpdateListFilter();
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
        _panels.Changed -= OnPanelsChanged;
        Pager.PageChanged -= OnPageChanged;
        if (IsApp)
        {
            _capture.Packets.CollectionChanged -= OnCapturePacketsChanged;
            _capture.PropertyChanged -= OnCaptureChanged;
        }
        else
        {
            _library.PacketRows.CollectionChanged -= OnLibraryPacketsChanged;
            _library.PropertyChanged -= OnLibraryChanged;
        }
    }

    private string? ProcessName => IsApp ? _capture.SelectedApp?.Name : null;

    private string OwnerKey => IsApp && _capture.SelectedApp is not null ? "inferred" : "unknown";

    private string PanelRegion => IsApp ? "应用工作台" : "Web 工作台";

    private string PanelId(string key) => $"workbench.{_mode}.{key}";

    private BatchObservableCollection<PacketRowDto> SourcePackets() => IsApp ? _capture.Packets : _library.PacketRows;

    private string DefaultTab(string view) => view switch
    {
        "stats" => IsApp ? "app" : "host",
        _ => "all",
    };

    private void OnPageChanged(int page)
    {
        if (_view == "req" && !_batch)
        {
            Refresh();
        }
    }

    private async Task ApplyExpressionAsync(string expression)
    {
        // 事务字段（method / host / status / pid / len / 协议关键字）在视图层按 TxnRow 过滤：
        // 不把这类表达式交给包级显示过滤器（它不认这些字段），也不截断数据源。
        if (TxnFilter.TryCompile(expression, out var txnFilter))
        {
            _txnFilter = txnFilter;
            FilterBar.SetError(null);
            if (IsApp)
            {
                if (_captureFilterApplied)
                {
                    _capture.DisplayFilter = string.Empty;
                    await _capture.ApplyDisplayFilterAsync().ConfigureAwait(true);
                    _captureFilterApplied = false;
                }
            }
            else if (_libraryFilterApplied)
            {
                _library.FilterExpression = string.Empty;
                await _library.ApplyFilterAsync().ConfigureAwait(true);
                _libraryFilterApplied = false;
            }

            Refresh();
            return;
        }

        // 包级显示过滤语法（tcp.port == 80 / ip.addr == …）仍交给显示过滤器查询层。
        _txnFilter = TxnFilter.Empty;
        var failed = false;
        if (IsApp)
        {
            _capture.DisplayFilter = expression;
            await _capture.ApplyDisplayFilterAsync().ConfigureAwait(true);
            failed = _capture.StatusText.StartsWith("失败", StringComparison.Ordinal);
            // 失败时显示过滤器仍保留表达式（表内是上一次生效结果）：标记为待清理，切回事务过滤 / 清空时统一复位
            _captureFilterApplied = expression.Length > 0;
        }
        else
        {
            _library.FilterExpression = expression;
            await _library.ApplyFilterAsync().ConfigureAwait(true);
            failed = _library.StatusText.StartsWith("失败", StringComparison.Ordinal);
            _libraryFilterApplied = expression.Length > 0;
        }

        FilterBar.SetError(failed ? "表达式无效" : null);
        Refresh();
    }

    private async Task ClearListFilterAsync()
    {
        if (string.IsNullOrEmpty(FilterBar.Expression))
        {
            return;
        }

        FilterBar.Expression = string.Empty;
        await ApplyExpressionAsync(string.Empty).ConfigureAwait(true);
    }

    private async Task RunSelectionAsync(PacketRowDto packet)
    {
        if (IsApp)
        {
            _capture.SelectedPacket = packet;
            await _capture.InspectSelectedAsync().ConfigureAwait(true);
            if (!ReferenceEquals(_selectedPacket, packet))
            {
                return;
            }

            if (_capture.StatusText.StartsWith("失败", StringComparison.Ordinal))
            {
                DetailFailed?.Invoke(_capture.StatusText);
                return;
            }
        }
        else
        {
            await _library.InspectPacketAsync(packet.Id).ConfigureAwait(true);
            if (!ReferenceEquals(_selectedPacket, packet))
            {
                return;
            }

            if (_library.StatusText.StartsWith("失败", StringComparison.Ordinal))
            {
                DetailFailed?.Invoke(_library.StatusText);
                return;
            }
        }

        // 同一请求再次选中时 DetailText 文本未变、SetProperty 不通知；显式通知让详情坞刷出已读到的协议树。
        OnPropertyChanged(nameof(DetailText));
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
        SetFootNote($"共 {_batchRows.Count.ToString(CultureInfo.InvariantCulture)} 条可解码 · 仅处理当前通道封包 · 单行失败只在该行标注");
    }

    private void UpdateListFilter()
    {
        OnPropertyChanged(nameof(ListFilterVisible));
        OnPropertyChanged(nameof(ListFilterExpression));
        OnPropertyChanged(nameof(ListFilterSelectedText));
    }

    private Dictionary<string, int> BuildCounts(IReadOnlyList<TxnRow> rows)
    {
        // 单遍统计：请求各分类计数、拦截计数、统计维度去重键数；避免每个导航项各扫一遍全表（GC/CPU 治理）。
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var dims = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var group in Navigation)
        {
            foreach (var item in group.Items)
            {
                if (item.View == "req")
                {
                    counts[item.Key] = 0;
                }
                else if (item.View == "stats")
                {
                    dims[item.Tab] = new HashSet<string>(StringComparer.Ordinal);
                }
            }
        }

        var blocked = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.StatusKey != "pass")
            {
                blocked++;
            }

            foreach (var group in Navigation)
            {
                for (var j = 0; j < group.Items.Count; j++)
                {
                    var item = group.Items[j];
                    if (item.View == "req" && MatchesReqTab(item.Tab, row))
                    {
                        counts[item.Key]++;
                    }
                }
            }

            foreach (var dim in dims)
            {
                dim.Value.Add(TrafficAnalysis.TxnStatKey(dim.Key, row));
            }
        }

        foreach (var group in Navigation)
        {
            foreach (var item in group.Items)
            {
                if (item.View == "group")
                {
                    counts[item.Key] = GroupCount(item.Tab);
                }
                else if (item.View == "stats")
                {
                    counts[item.Key] = dims[item.Tab].Count;
                }
                else if (item.View == "block")
                {
                    counts[item.Key] = blocked;
                }
            }
        }

        return counts;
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

                SetFootNote($"共 {_groupRows.Count.ToString(CultureInfo.InvariantCulture)} 条{(IsApp ? "应用" : "域名")}会话 · 聚合键 = {(IsApp ? "进程 PID / 归属" : "主机名（域名）")}");
                break;
            case "stats":
                if (_statDim != _tab)
                {
                    _statDim = _tab;
                    OnPropertyChanged(nameof(StatDimension));
                }

                var stats = TrafficAnalysis.TxnStats(_tab, rows);
                ReplaceAll(_statRows, stats);
                SetFootNote($"共 {stats.Count.ToString(CultureInfo.InvariantCulture)} 项统计 · 占比按请求数计算 · 合计恒等于全量");
                break;
            case "block":
                var block = TrafficAnalysis.TxnBlock(rows);
                ReplaceAll(_blockRows, block);
                SetFootNote($"共 {block.Count.ToString(CultureInfo.InvariantCulture)} 条待处理记录 · 只列非「放行」事务");
                break;
            default:
                // 「全部请求」分类无需先复制全表：直接按页切片投影（GC 治理）。
                if (_tab == "all")
                {
                    Pager.SetTotal(rows.Count);
                    var (allStart, allEnd) = Pager.Slice(rows.Count);
                    SyncReqRows([.. rows.Skip(allStart).Take(allEnd - allStart)]);
                    break;
                }

                var matched = new List<TxnRow>();
                for (var i = 0; i < rows.Count; i++)
                {
                    if (MatchesReqTab(_tab, rows[i]))
                    {
                        matched.Add(rows[i]);
                    }
                }

                Pager.SetTotal(matched.Count);
                var (start, end) = Pager.Slice(matched.Count);
                SyncReqRows([.. matched.Skip(start).Take(end - start)]);
                break;
        }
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

    /// <summary>面板显隐 → 导航条目可见性、详情面板显隐（§26.3）；当前视图被隐藏时切到请求列表。</summary>
    private void ApplyPanelLayout()
    {
        var visibility = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (key, _) in Views)
        {
            visibility[key] = IsPanelVisible(key);
        }

        _viewVisibility = visibility;
        _dockVisible = IsPanelVisible(DockPanelKey);
        OnPropertyChanged(nameof(ViewVisibility));
        RaiseLayoutState();
        if (IsPanelVisible(_view))
        {
            return;
        }

        foreach (var (key, _) in Views)
        {
            if (IsPanelVisible(key))
            {
                SelectView(key, DefaultTab(key));
                return;
            }
        }

        // 全部隐藏（配置中心已拒绝，这里兜底外部直接调服务）：强制回到请求列表。
        _viewVisibility = new Dictionary<string, bool>(visibility, StringComparer.Ordinal) { ["req"] = true };
        OnPropertyChanged(nameof(ViewVisibility));
        SelectView("req", DefaultTab("req"));
    }

    private void RaiseLayoutState()
    {
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(Tab));
        OnPropertyChanged(nameof(Batch));
        OnPropertyChanged(nameof(InspectOpen));
        OnPropertyChanged(nameof(ShowReqTable));
        OnPropertyChanged(nameof(ShowGroupTable));
        OnPropertyChanged(nameof(ShowStatTable));
        OnPropertyChanged(nameof(ShowBlockTable));
        OnPropertyChanged(nameof(ShowBatchTable));
        OnPropertyChanged(nameof(ShowPager));
        OnPropertyChanged(nameof(ShowFootNote));
        OnPropertyChanged(nameof(ShowInspect));
        OnPropertyChanged(nameof(ListFilterVisible));
    }

    private void OnCapturePacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptureViewModel.DetailText))
        {
            OnPropertyChanged(nameof(DetailText));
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
            OnPropertyChanged(nameof(DetailText));
            return;
        }

        if (e.PropertyName is nameof(MainViewModel.SelectedSession) or nameof(MainViewModel.CurrentSessionId))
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

    /// <summary>批量解码表行（包号 / 协议 / Hex 预览）。</summary>
    /// <param name="Sequence">包号（带 # 前缀）。</param>
    /// <param name="Proto">协议标签。</param>
    /// <param name="Hex">Hex 预览（前 24 字节，超出以省略号结尾）。</param>
    internal sealed record BatchRow(string Sequence, string Proto, string Hex);
}
