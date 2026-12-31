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
/// 应用 / Web 抓包工作台（原型 <c>renderTxnWs</c> §29.13 / FatbeansCreater · Reqable 布局）：
/// 左侧 136px 分组导航卡片（请求分类 / 会话 / 统计分析 / 拦截改写）+ 主卡片（过滤表达式查询行 + 请求列表 / 批量解码 +
/// 分页脚 + 底部请求详情面板 + 列表筛选条）+ 可收起右侧功能坞（由外壳承载）。
/// 纯视图（MVVM §30.1）：状态、行投影、计数、分页、批量解码与显隐全部来自 <see cref="TxnWorkbenchViewModel"/>，
/// 视图只构建控件树、绑定属性变化并把点击转发给视图模型命令。
/// </summary>
internal sealed class TxnWorkbenchPage : IDisposable
{
    private readonly TxnWorkbenchViewModel _vm;
    private readonly MainWindow _host;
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
    private readonly Control _reqTable;
    private readonly Control _groupTable;
    private readonly ContentControl _statHost = new();
    private readonly Control _blockTable;
    private readonly Control _batchTable;
    private readonly BindingScope _scope = new();
    private readonly PacketContextMenu? _packetMenu;

    /// <summary>构建应用 / Web 工作台页。</summary>
    /// <param name="vm">通道工作台视图模型（应用或 Web；状态与命令的唯一来源）。</param>
    /// <param name="host">宿主窗口（详情坞依赖的剪贴板 / 导出 / 快捷键入口）。</param>
    public TxnWorkbenchPage(TxnWorkbenchViewModel vm, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        _vm = vm;
        _host = host;
        var app = vm.IsApp;

        _dock = new DetailDock(
            host,
            (packetId, source, offset) => vm.LoadPacketHexAsync(packetId, source, offset),
            (packetId, source) => vm.LoadPacketNotesAsync(packetId, source),
            (anchor, text) => vm.AddPacketNoteAsync(anchor, text),
            note => vm.RemovePacketNoteAsync(note),
            compact: true);
        // 备注在任一页面增删都发应用事件 NoteChanged：本页详情坞按「包 + 来源」增量刷新
        EventHandler<NoteChanged> notesHandler = (_, change) => _dock.RefreshNotes(change);
        vm.NotesChanged += notesHandler;
        _scope.Add(() => vm.NotesChanged -= notesHandler);
        _dock.SetChannel(app ? "应用通道" : "Web 通道");
        _packetMenu = host.ContextMenus is { } contextMenus ? new PacketContextMenu(contextMenus, host, host.Notifications) : null;
        Func<TxnRow, Control, Task>? packetMenu = _packetMenu is null ? null : PacketMenu;

        _filterBar = new FilterBar(vm.FilterBar);
        _scope.Add(() => _filterBar.Dispose());
        _pager = new PagerBar(vm.Pager);
        _scope.Add(() => _pager.Dispose());
        _nav = new GroupNav(vm.Navigation, (view, tab) => vm.SelectView(view, tab));

        _reqTable = Ui.TableList(
            app ? BuildAppReqColumns() : BuildWebReqColumns(),
            vm.ReqRows,
            row => vm.SelectPacket(row.Packet),
            "当前分类无匹配请求",
            app
                ? "选择目标应用后点击工具栏「启动」开始应用抓包；若已选分类，切回「全部请求」可查看全部。"
                : "在「会话管理」导入抓包文件（pcap / pcapng / har）并选择会话后显示；若已选分类，切回「全部请求」可查看全部。",
            30,
            contextMenu: packetMenu);
        _groupTable = Ui.TableList(
            app ? BuildAppGroupColumns() : BuildWebGroupColumns(),
            vm.GroupRows,
            row => vm.SelectPacket(row.FirstPacket),
            "当前筛选无会话",
            app ? "应用会话按进程聚合；进程归属来自 §21 证据，无证据时归入「未知」。" : "域名会话按主机聚合；未解密流量只呈现主机与字节，不伪造方法与路径（CH25）。",
            30);
        _blockTable = Ui.TableList(
            BuildBlockColumns(),
            vm.BlockRows,
            row => vm.SelectPacket(row.Packet),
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
            vm.BatchRows,
            null,
            "暂无可解码的包",
            "批量解码只处理当前通道的封包（取前 2 条预览 Hex）；逐字节核对请选中行后在底部详情面板查看。",
            28);

        var tableHost = new Grid();
        tableHost.Children.Add(_reqTable);
        tableHost.Children.Add(_groupTable);
        tableHost.Children.Add(_statHost);
        tableHost.Children.Add(_blockTable);
        tableHost.Children.Add(_batchTable);

        _footNote = Ui.Text(vm.FootNote, 10.5, Ui.P.Muted);
        _footNote.VerticalAlignment = VerticalAlignment.Center;
        _inspectButton = new ShellToolButton("详情面板", "cube", () => vm.ToggleInspectCommand.Execute(null), on: vm.InspectOpen);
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

        _batchButton = new ShellToolButton("批量解码", "cube", () => vm.ToggleBatchCommand.Execute(null), on: false);
        ToolTip.SetTip(_batchButton.Root, "批量解码：展示封包 Hex 预览");
        var toolButton = new ShellToolButton("工具", "sliders", () => host.ToggleDock());
        ToolTip.SetTip(toolButton.Root, "打开 / 收起右侧工具面板（功能坞）");
        _filterBar.AddRightExtra(_batchButton.Root);
        _filterBar.AddRightExtra(toolButton.Root);

        _inspectHost = new Border
        {
            Child = _dock.Root,
            Margin = new Thickness(8, 4, 8, 8),
            IsVisible = vm.ShowInspect,
        };
        _dock.Root.Margin = default;

        _listFilterChip = Ui.Text(vm.ListFilterExpression, 10, Ui.P.AccentText, mono: true, ellipsis: true);
        _listFilterSelected = Ui.Text(vm.ListFilterSelectedText, 10, Ui.P.Muted);
        var clearFilter = Ui.Clickable(
            Ui.Text("清空", 10, Ui.P.Muted),
            () => vm.ClearListFilterCommand.Execute(null),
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
            IsVisible = vm.ListFilterVisible,
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { chipRow, _listFilterSelected },
            },
        };
        Grid.SetColumn(_listFilterSelected, 1);

        var cardBody = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto") };
        cardBody.Children.Add(_filterBar.Root);
        cardBody.Children.Add(tableHost);
        cardBody.Children.Add(foot);
        cardBody.Children.Add(_inspectHost);
        cardBody.Children.Add(_listFilter);
        // 详情坞高度跟随卡片尺寸自适应：大窗口按 45%（上限 520）；矮窗口按 42%（下限 170）给表格留出空间。
        cardBody.SizeChanged += (_, e) => UpdateInspectHeight(e.NewSize.Width, e.NewSize.Height);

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
        Grid.SetRow(_inspectHost, 3);
        Grid.SetRow(_listFilter, 4);

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(10, 8, 10, 8),
        };
        body.Children.Add(_nav.Root);
        Grid.SetColumn(mainCard, 1);
        body.Children.Add(mainCard);
        Root = body;

        // ───────────── 绑定：视图模型属性 → 控件（视图不持有任何业务状态） ─────────────
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.View), () => _nav.SetActive(vm.View, vm.Tab));
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.Tab), () => _nav.SetActive(vm.View, vm.Tab));
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.Counts), () => _nav.SetCounts(vm.Counts));
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ViewVisibility), () =>
        {
            foreach (var (key, visible) in vm.ViewVisibility)
            {
                _nav.SetViewVisible(key, visible);
            }
        });
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowReqTable), () => _reqTable.IsVisible = vm.ShowReqTable);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowGroupTable), () => _groupTable.IsVisible = vm.ShowGroupTable);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowStatTable), () => _statHost.IsVisible = vm.ShowStatTable);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowBlockTable), () => _blockTable.IsVisible = vm.ShowBlockTable);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowBatchTable), () => _batchTable.IsVisible = vm.ShowBatchTable);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowPager), () => _pager.Root.IsVisible = vm.ShowPager);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowFootNote), () => _footNote.IsVisible = vm.ShowFootNote);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.FootNote), () => _footNote.Text = vm.FootNote);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ShowInspect), () => _inspectHost.IsVisible = vm.ShowInspect);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.InspectOpen), () => _inspectButton.SetOn(vm.InspectOpen));
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.Batch), () => _batchButton.SetOn(vm.Batch));
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ListFilterVisible), () => _listFilter.IsVisible = vm.ListFilterVisible);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ListFilterExpression), () => _listFilterChip.Text = vm.ListFilterExpression);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.ListFilterSelectedText), () => _listFilterSelected.Text = vm.ListFilterSelectedText);
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.StatDimension), () =>
        {
            if (vm.StatDimension.Length > 0)
            {
                _statHost.Content = BuildStatTable(vm.StatRows, vm.StatDimension);
            }
        });
        _scope.Watch(vm, nameof(TxnWorkbenchViewModel.DetailText), () =>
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

    /// <summary>
    /// 请求行右键菜单（§24.2）：分组、文案、快捷键与禁用原因来自上下文菜单用例的模型，
    /// 本页提供详情 / 字节视图 / 追踪流 / 改包 / 协议筛选 / 导出 / 复制字节的落点。
    /// </summary>
    private async Task PacketMenu(TxnRow row, Control anchor)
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
            OpenDetail = () => _vm.SelectPacket(packet),
            OpenBinary = () =>
            {
                _vm.SelectPacket(packet);
                _dock.ShowHex();
            },
            Follow = _vm.ActiveSessionId is { } sessionId ? () => _host.OpenFollow(sessionId) : null,
            Modify = _vm.ActiveSessionId is { } modifySession
                ? () => _host.OpenModify(packet.Id, packet.Sequence, modifySession, packet.Flow)
                : null,
            AddNote = () =>
            {
                _vm.SelectPacket(packet);
                _dock.ShowHex();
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
        var data = new PacketMenuData(packet.Id, packet.Sequence, packet.Flow, row.ProcessName, ProtocolKeyword(row), PacketSummary(row), TrafficAnalysis.ProtoLabel(packet), bookmarked);
        await _packetMenu!.ShowAsync(anchor, data, hooks).ConfigureAwait(true);
    }

    /// <summary>底部详情坞高度自适应：随卡片高度伸缩并夹取上下限，宽度过窄时略降占比避免主表被挤扁。</summary>
    /// <param name="width">卡片宽度（px）。</param>
    /// <param name="height">卡片高度（px）。</param>
    private void UpdateInspectHeight(double width, double height)
    {
        // 矮窗口进一步收紧紧凑坞高度，把空间让给上方请求表；常规窗口保持 45% / 窄卡片 38%
        if (height < 600)
        {
            _inspectHost.Height = Math.Clamp(height * 0.36, 140, 220);
            return;
        }

        var ratio = width < 560 ? 0.38 : 0.45;
        var min = width < 560 ? 160 : 180;
        _inspectHost.Height = Math.Clamp(height * ratio, min, 520);
    }

    /// <summary>按协议筛选用的表达式关键字：映射到过滤 DSL 的布尔协议字段（如 <c>http</c> / <c>http2</c> / <c>tls</c> / <c>websocket</c>）。</summary>
    private static string? ProtocolKeyword(TxnRow row) => FilterExpressionBuilder.ProtocolKeyword(row.Packet.AppProtocol);

    /// <summary>包摘要（复制到剪贴板的一行文本：请求行 + 状态 + 时间）。</summary>
    private static string PacketSummary(TxnRow row)
    {
        var target = string.Concat(row.Host, row.Path);
        var head = string.IsNullOrWhiteSpace(row.Method) ? target : $"{row.Method} {target}";
        return $"{head} {row.StatusLabel} {row.Time}".Trim();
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

    private static IReadOnlyList<UiColumn<TxnRow>> BuildAppReqColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnRow>("序号", new GridLength(44), row => Ui.Text(row.Packet.Sequence.ToString(CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("时间", new GridLength(62), row => Ui.Text(row.Time, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("进程", new GridLength(96), row => Ui.Text(row.ProcessName, 11, palette.Text, FontWeight.SemiBold, ellipsis: true)),
            new UiColumn<TxnRow>("PID", new GridLength(46), row => Ui.Text(row.Packet.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—", 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("方法", new GridLength(46), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(62), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("访问地址", new GridLength(1, GridUnitType.Star), AddressCell),
            new UiColumn<TxnRow>("状态", new GridLength(58), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(46), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("备注", new GridLength(42), row => Ui.Text(row.StatusKey switch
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
            new UiColumn<TxnRow>("来源", new GridLength(92), row => Ui.Text(row.ProcessName, 11, palette.Text, ellipsis: true)),
            new UiColumn<TxnRow>("方法", new GridLength(46), row => Ui.Text(row.Method, 10, palette.Muted, mono: true)),
            new UiColumn<TxnRow>("协议", new GridLength(62), row => Ui.ProtoTag(row.ProtoLabel, row.ProtoKey)),
            new UiColumn<TxnRow>("访问地址", new GridLength(1, GridUnitType.Star), AddressCell),
            new UiColumn<TxnRow>("状态", new GridLength(58), StatusCell),
            new UiColumn<TxnRow>("大小", new GridLength(46), row => Ui.Text(row.Packet.CapturedLength.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<TxnRow>("加密", new GridLength(56), row => CryptoCell(row)),
            new UiColumn<TxnRow>("备注", new GridLength(42), row => Ui.Text(row.StatusKey switch
            {
                "blocked" => "拦截",
                "modified" => "改写",
                "sent" => "发送",
                _ => string.Empty,
            }, 10, palette.Muted)),
        ];
    }

    private static IReadOnlyList<UiColumn<TxnWorkbenchViewModel.BatchRow>> BuildBatchColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<TxnWorkbenchViewModel.BatchRow>("包", new GridLength(56), row => Ui.Text(row.Sequence, 10.5, palette.Text, mono: true)),
            new UiColumn<TxnWorkbenchViewModel.BatchRow>("协议", new GridLength(80), row => Ui.Text(row.Proto, 10.5, palette.Muted, mono: true)),
            new UiColumn<TxnWorkbenchViewModel.BatchRow>("Hex 预览", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Hex, 10, palette.Muted, mono: true, ellipsis: true)),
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

    private static Control BuildStatTable(System.Collections.ObjectModel.ObservableCollection<StatRow> rows, string dim)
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
        return Ui.TableList(columns, rows, null, "当前筛选无数据", "统计分析按请求数占比排序；切换维度查看应用 / 域名 / 处理结果 / 协议。", 28);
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
}
