namespace NetLens.UI;

using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Menus;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.UI.Services;

/// <summary>
/// 右侧功能坞的「详情」面板（原型 <c>renderDetailPanel</c> §24）：包标题 + 标签 + 五元组/结论 +
/// 「协议树 / 字节」双视图（字节视图为 §24 的 Hex 转储简化落地，单次最多 4096 字节）+ 复制动作。
/// 空态显示引导文案（选择一条包查看详情）；协议树文本来自当前页视图模型的 <c>DetailText</c>。
/// </summary>
internal sealed class DetailDock
{
    private readonly MainWindow _host;
    private readonly Func<long, ByteViewSource, int, Task<PacketHexDto?>> _loadHex;
    private readonly Func<long, ByteViewSource, Task<IReadOnlyList<PacketNote>>> _loadNotes;
    private readonly Func<NoteAnchor, string, Task<string?>> _addNote;
    private readonly Func<PacketNote, Task<string?>> _removeNote;
    private readonly TextBlock _title;
    private readonly WrapPanel _tags;
    private readonly TextBlock _time;
    private readonly TextBlock _flow;
    private readonly TextBlock _length;
    private readonly TextBlock _direction;
    private readonly TextBlock _verdict;
    private readonly TextBlock _experts;
    private readonly SelectableTextBlock _detail;
    private readonly ProtocolTreeView _tree = new();
    private readonly WrapPanel _treeTools;
    private readonly HexTextView _hex;
    private readonly ScrollViewer _detailScroll;
    private readonly ScrollViewer _hexScroll;
    private readonly TextBlock _tabTreeLabel;
    private readonly TextBlock _tabHexLabel;
    private readonly TextBlock _hexInfo;
    private readonly TextBlock _hexStatus;
    private readonly TextBox _findInput;
    private readonly TextBlock _findCount;
    private readonly Grid _findBar;
    private readonly WrapPanel _rowBar;
    private readonly Dictionary<int, TextBlock> _rowLabels = [];
    private readonly WrapPanel _legend;
    private readonly TextBlock _bandLabel;
    private readonly Dictionary<ByteViewSource, TextBlock> _sourceLabels = [];
    private readonly Dictionary<ByteTextEncoding, TextBlock> _encodingLabels = [];
    private readonly Dictionary<int, TextBlock> _offsetLabels = [];
    private readonly TextBlock _caseLabel;
    private readonly TextBlock _copyLabel;
    private readonly Border _exportButton;
    private readonly TextBlock _footer;
    private readonly Grid _content;
    private readonly StackPanel _empty;
    private readonly StackPanel _noteArea;
    private readonly Grid _noteEditor;
    private readonly TextBlock _noteScope;
    private readonly TextBox _noteInput;
    private readonly TextBlock _noteHint;
    private readonly WrapPanel _noteChips;
    private IReadOnlyList<PacketNote> _notes = [];
    private ByteRange _noteRange;
    private int _notesGeneration;
    private string _detailText = string.Empty;
    private string _channelText = "网卡通道";
    private HexDump? _dump;
    private HexFindResult _find = new([], 0, false);
    private int _findIndex = -1;
    private int _bytesPerRow = HexDumpFormatter.DefaultBytesPerRow;
    /// <summary>用户手动选过每行字节数后不再随面板宽度自动换档（仍会缩放字号适配宽度）。</summary>
    private bool _bytesPerRowPinned;
    private ByteTextEncoding _encoding = ByteTextEncoding.Auto;
    private ByteViewSource _source = ByteViewSource.RawFrame;
    /// <summary>按窗口分页的窗口起点（字节，相对当前来源）；换包 / 换来源时归零。</summary>
    private int _windowOffset;
    private Control _windowPrev = null!;
    private Control _windowNext = null!;
    private bool _bandOn = true;
    private IReadOnlyList<ByteRegion> _regions = [];
    private int _offsetBase = 16;
    private bool _upperCase;
    private bool _findOpen;
    private bool _hexMode;
    private long? _hexLoadedId;
    private int _hexGeneration;

    /// <summary>构造详情面板。</summary>
    /// <param name="host">宿主窗口（复制动作与异常兜底）。</param>
    /// <param name="loadHex">按包 ID 与字节来源读取字节（由当前页视图模型提供）。</param>
    /// <param name="loadNotes">按包 ID 与字节来源读取选区备注（§24.2（11））。</param>
    /// <param name="addNote">保存选区备注；成功返回 <c>null</c>，失败返回原因。</param>
    /// <param name="removeNote">删除选区备注；成功返回 <c>null</c>，失败返回原因。</param>
    /// <param name="compact">底部横置布局（元信息在左、协议树 / 字节在右），适配 236 px 高的底部面板；缺省为右侧竖置布局。</param>
    public DetailDock(
        MainWindow host,
        Func<long, ByteViewSource, int, Task<PacketHexDto?>> loadHex,
        Func<long, ByteViewSource, Task<IReadOnlyList<PacketNote>>> loadNotes,
        Func<NoteAnchor, string, Task<string?>> addNote,
        Func<PacketNote, Task<string?>> removeNote,
        bool compact = false)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(loadHex);
        ArgumentNullException.ThrowIfNull(loadNotes);
        ArgumentNullException.ThrowIfNull(addNote);
        ArgumentNullException.ThrowIfNull(removeNote);
        _host = host;
        _loadHex = loadHex;
        _loadNotes = loadNotes;
        _addNote = addNote;
        _removeNote = removeNote;
        var palette = Ui.P;

        _title = Ui.Text("包详情", 13, palette.Text, FontWeight.SemiBold);
        _tags = new WrapPanel { Orientation = Orientation.Horizontal };
        _time = ValueText();
        _flow = ValueText();
        _length = ValueText();
        _direction = ValueText();
        _verdict = ValueText();
        _experts = ValueText();

        // 紧凑（底部）坞改上下竖排：键值两两并排，6 项压成 3 行，把高度让给下方的协议树 / 字节区
        var kv = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(compact ? "Auto,*,Auto,*" : "Auto,*"),
            RowDefinitions = new RowDefinitions(compact ? "Auto,Auto,Auto" : "Auto,Auto,Auto,Auto,Auto,Auto"),
            RowSpacing = compact ? 4 : 6,
            ColumnSpacing = 10,
        };
        var kvCells = new (string Label, Control Value)[]
        {
            ("时间", _time), ("流", _flow), ("长度", _length),
            ("方向", _direction), ("结论", _verdict), ("专家", _experts),
        };
        for (var i = 0; i < kvCells.Length; i++)
        {
            AddKv(kv, compact ? i / 2 : i, kvCells[i].Label, kvCells[i].Value, compact ? (i % 2) * 2 : 0);
        }

        _detail = new SelectableTextBlock
        {
            Text = string.Empty,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            Foreground = palette.Text,
            TextWrapping = TextWrapping.NoWrap,
        };
        // 树与纯文本共用同一个滚动区：有结构化详情时显示可折叠树，否则回落到文本
        var detailBody = new StackPanel { Spacing = 2 };
        detailBody.Children.Add(_tree);
        detailBody.Children.Add(_detail);
        _detailScroll = new ScrollViewer
        {
            Content = detailBody,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // §24.2 真虚拟化：只绘制视口内的可见行，外层 ScrollViewer 负责滚动
        _hex = new HexTextView();
        _hexScroll = new ScrollViewer
        {
            Content = _hex,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsVisible = false,
        };

        _hexStatus = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true, ellipsis: true);
        _hexStatus.IsVisible = false;
        _hexStatus.Margin = new Thickness(0, 4, 0, 0);
        _hex.SelectionChanged += (_, _) => UpdateHexStatus();
        _hex.CopyRequested += (_, _) => _ = _host.RunSafeAsync(CopyAsync);
        _hex.PointerMoved += OnHexPointerMoved;
        _hex.PointerExited += (_, _) => ToolTip.SetTip(_hex, null);
        // 右键菜单走上下文菜单模型（§24.1）：选区可用性、分组与文案由用例决定，见 OnHexPointerPressed。
        _hex.AddHandler(
            InputElement.PointerPressedEvent,
            OnHexPointerPressed,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        ToolTip.SetShowDelay(_hex, 250);
        // 字节区宽度变化时重新挑选每行字节数并缩放字号，让字节内容跟着面板容器走
        _hexScroll.SizeChanged += (_, _) => AutoFitHex();
        ScrollViewer.SetIsScrollChainingEnabled(_hexScroll, true);
        ScrollViewer.SetIsScrollChainingEnabled(_detailScroll, true);

        // §24.2（11）选区备注：单行编辑条（Enter 保存 / Esc 取消）+ chips（点即选中对应字节）
        _noteScope = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true);
        _noteInput = Ui.Input(watermark: "备注（不写入日志，仅本机保存）", height: 22);
        _noteInput.MaxLength = ManagePacketNotesUseCase.MaxTextLength;
        _noteInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _ = _host.RunSafeAsync(SaveNoteAsync);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseNoteEditor();
            }
        };
        _noteHint = Ui.Text(string.Empty, 9, palette.Muted, ellipsis: true);
        var noteSave = Ui.Clickable(Ui.Text("保存", 9.5, palette.AccentText), () => _ = _host.RunSafeAsync(SaveNoteAsync), radius: 4, padding: new Thickness(5, 1, 5, 1));
        var noteCancel = Ui.Clickable(Ui.Text("取消", 9.5, palette.Muted), () => CloseNoteEditor(), radius: 4, padding: new Thickness(5, 1, 5, 1));
        _noteEditor = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 4,
            Margin = new Thickness(0, 2, 0, 2),
            IsVisible = false,
        };
        _noteEditor.Children.Add(_noteScope);
        Grid.SetColumn(_noteInput, 1);
        Grid.SetColumn(noteSave, 2);
        Grid.SetColumn(noteCancel, 3);
        _noteEditor.Children.Add(_noteInput);
        _noteEditor.Children.Add(noteSave);
        _noteEditor.Children.Add(noteCancel);
        Grid.SetRow(_noteHint, 1);
        Grid.SetColumnSpan(_noteHint, 4);
        _noteEditor.Children.Add(_noteHint);

        _noteChips = new WrapPanel { Orientation = Orientation.Horizontal };
        _noteChips.Margin = new Thickness(0, 2, 0, 0);
        _noteChips.IsVisible = false;
        _noteArea = new StackPanel();
        _noteArea.Children.Add(_noteEditor);
        _noteArea.Children.Add(_noteChips);
        _noteArea.IsVisible = false;

        // 协议树 / 字节视图占满剩余高度（* 行）：不设固定高度，也不包外层 ScrollViewer，
        // 否则 * 行会在无限高度下塌缩成固定值，看起来「没占满剩下区域」。高度不足时由 Grid 先压缩本行。
        var bodyHost = new Grid { MinHeight = compact ? 40 : 60 };
        bodyHost.Children.Add(_detailScroll);
        bodyHost.Children.Add(_hexScroll);

        _tabTreeLabel = Ui.Text("协议树", 10.5, palette.Text, FontWeight.SemiBold);
        _tabHexLabel = Ui.Text("字节", 10.5, palette.Muted);
        var treeTab = Ui.Clickable(_tabTreeLabel, () => SetHexMode(false), radius: 4, padding: new Thickness(6, 2, 6, 2));
        var hexTab = Ui.Clickable(_tabHexLabel, () => SetHexMode(true), radius: 4, padding: new Thickness(6, 2, 6, 2));
        _hexInfo = Ui.Text(string.Empty, 9.5, palette.Muted, ellipsis: true);
        _hexInfo.HorizontalAlignment = HorizontalAlignment.Right;

        _rowBar = ChipRow();
        _rowBar.VerticalAlignment = VerticalAlignment.Center;
        _rowBar.Margin = new Thickness(0, 0, 0, 2);
        _rowBar.IsVisible = false;
        // 来源 / 行宽 / 窗口 / 基数 / 编码 / 大小写 / 色带全部塞进同一个换行容器：
        // 拆成多行 StackPanel 时，窄坞下每行都可能被裁，叠在一起看起来像组件重叠。
        foreach (var (source, label) in (ValueTuple<ByteViewSource, string>[])
                 [
                     (ByteViewSource.RawFrame, "原始帧"), (ByteViewSource.TransportPayload, "载荷"),
                     (ByteViewSource.ReassembledStream, "重组流"), (ByteViewSource.DecryptedAppLayer, "明文"),
                     (ByteViewSource.ModifiedPreview, "改包预览"),
                 ])
        {
            var chipLabel = Ui.Text(label, 9.5, palette.Muted);
            _sourceLabels[source] = chipLabel;
            _rowBar.Children.Add(Ui.Clickable(chipLabel, () => SetSource(source), radius: 999, padding: new Thickness(5, 1, 5, 1)));
        }

        _rowBar.Children.Add(Ui.Text("·", 9.5, palette.Muted));
        foreach (var size in (int[])[8, 16, 32])
        {
            var label = Ui.Text(size.ToString(), 9.5, palette.Muted, mono: true);
            _rowLabels[size] = label;
            _rowBar.Children.Add(Ui.Clickable(label, () => SetBytesPerRow(size), radius: 999, padding: new Thickness(5, 1, 5, 1)));
        }

        // §24.2（10）按窗口分页：大包只渲染一个窗口，翻页按钮按当前窗口边界显隐
        _windowPrev = Ui.Clickable(
            Ui.Text("◀ 窗", 9.5, palette.Muted, mono: true),
            () => _ = _host.RunSafeAsync(() => ShiftWindowAsync(-1)),
            radius: 999,
            padding: new Thickness(5, 1, 5, 1));
        _windowNext = Ui.Clickable(
            Ui.Text("窗 ▶", 9.5, palette.Muted, mono: true),
            () => _ = _host.RunSafeAsync(() => ShiftWindowAsync(1)),
            radius: 999,
            padding: new Thickness(5, 1, 5, 1));
        _windowPrev.IsVisible = false;
        _windowNext.IsVisible = false;
        _rowBar.Children.Add(_windowPrev);
        _rowBar.Children.Add(_windowNext);

        _rowBar.Children.Add(Ui.Text("·", 9.5, palette.Muted));
        foreach (var (encoding, label) in (ValueTuple<ByteTextEncoding, string>[])
                 [
                     (ByteTextEncoding.Auto, "Auto"), (ByteTextEncoding.Ascii, "ASCII"),
                     (ByteTextEncoding.Utf8, "UTF-8"), (ByteTextEncoding.Latin1, "Latin-1"),
                 ])
        {
            var chipLabel = Ui.Text(label, 9.5, palette.Muted, mono: true);
            _encodingLabels[encoding] = chipLabel;
            _rowBar.Children.Add(Ui.Clickable(chipLabel, () => SetEncoding(encoding), radius: 999, padding: new Thickness(5, 1, 5, 1)));
        }

        _caseLabel = Ui.Text("Aa", 9.5, palette.Muted, mono: true);
        _rowBar.Children.Add(Ui.Clickable(_caseLabel, ToggleCase, radius: 999, padding: new Thickness(5, 1, 5, 1)));
        _rowBar.Children.Add(Ui.Text("·", 9.5, palette.Muted));
        _bandLabel = Ui.Text("色带", 9.5, palette.Muted);
        _rowBar.Children.Add(Ui.Clickable(_bandLabel, ToggleBand, radius: 999, padding: new Thickness(5, 1, 5, 1)));
        _rowBar.Children.Add(Ui.Text("·", 9.5, palette.Muted));
        foreach (var (baseValue, label) in (ValueTuple<int, string>[])[(16, "0x"), (10, "dec")])
        {
            var chipLabel = Ui.Text(label, 9.5, palette.Muted, mono: true);
            _offsetLabels[baseValue] = chipLabel;
            _rowBar.Children.Add(Ui.Clickable(chipLabel, () => SetOffsetBase(baseValue), radius: 999, padding: new Thickness(5, 1, 5, 1)));
        }

        StyleRowChips();

        // 协议树模式下的操作条（全展开 / 全折叠），仅树视图可见
        _treeTools = ChipRow();
        _treeTools.IsVisible = false;
        _treeTools.Children.Add(Ui.Clickable(
            Ui.Text("全展开", 9.5, palette.Muted),
            () => _tree.ExpandAll(),
            radius: 999,
            padding: new Thickness(5, 1, 5, 1)));
        _treeTools.Children.Add(Ui.Clickable(
            Ui.Text("全折叠", 9.5, palette.Muted),
            () => _tree.CollapseAll(),
            radius: 999,
            padding: new Thickness(5, 1, 5, 1)));

        // 页签与来源说明共用一行（星号列只放会省略的文本）；行字节/基数芯片单独一行用 WrapPanel 换行。
        // 原先是「Auto,Auto,Auto,*」四列单行：窄坞宽下 Auto 列按内容撑满、星号列被压到 0，超出 Border 的部分被裁掉后看起来像组件重叠。
        var headRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
            ColumnSpacing = 2,
        };
        Grid.SetColumn(treeTab, 0);
        Grid.SetColumn(hexTab, 1);
        Grid.SetColumn(_hexInfo, 2);
        headRow.Children.Add(treeTab);
        headRow.Children.Add(hexTab);
        headRow.Children.Add(_hexInfo);
        var header = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(0, 0, 0, 4),
            Children = { headRow, _rowBar, _treeTools },
        };

        _findInput = Ui.Input(watermark: "查找 Hex（45 00 7f）或文本…", mono: true, height: 22);
        _findInput.TextChanged += (_, _) => RunFind(reset: true);
        _findCount = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true);
        _findCount.MinWidth = 48;
        _findCount.Margin = new Thickness(4, 0, 0, 0);
        _findBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"),
            ColumnSpacing = 2,
            Margin = new Thickness(0, 2, 0, 4),
            IsVisible = false,
        };
        var findPrev = Ui.Clickable(Ui.Text("↑", 11, palette.Muted), () => StepFind(-1), radius: 4, padding: new Thickness(4, 1, 4, 1));
        var findNext = Ui.Clickable(Ui.Text("↓", 11, palette.Muted), () => StepFind(1), radius: 4, padding: new Thickness(4, 1, 4, 1));
        Grid.SetColumn(_findInput, 0);
        Grid.SetColumn(_findCount, 1);
        Grid.SetColumn(findPrev, 2);
        Grid.SetColumn(findNext, 3);
        _findBar.Children.Add(_findInput);
        _findBar.Children.Add(_findCount);
        _findBar.Children.Add(findPrev);
        _findBar.Children.Add(findNext);

        // 图例用 WrapPanel：详情坞宽度放不下四段时会自动换行，避免末段（应用）被裁掉
        _legend = new WrapPanel { Orientation = Orientation.Horizontal };
        _legend.Margin = new Thickness(0, 3, 0, 0);
        _legend.IsVisible = false;

        // 底部三段（字节状态 / 选区备注 / 色带图例）合并成一个 Auto 行：
        // 多行 Auto 在低高度容器里会把 * 行压到 0，剩余内容越界后被裁切，表现为互相压住。
        _legend.MaxHeight = compact ? 0 : 34;
        _legend.ClipToBounds = true;
        var bottomBar = new StackPanel();
        bottomBar.Children.Add(_hexStatus);
        bottomBar.Children.Add(_noteArea);
        if (!compact)
        {
            bottomBar.Children.Add(_legend);
        }

        var noteGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        noteGrid.Children.Add(header);
        Grid.SetRow(_findBar, 1);
        noteGrid.Children.Add(_findBar);
        Grid.SetRow(bodyHost, 2);
        noteGrid.Children.Add(bodyHost);
        Grid.SetRow(bottomBar, 3);
        noteGrid.Children.Add(bottomBar);

        // 局部手势（§24.2（13））：同手势三个页面各登记一次，由可见的那个详情坞响应
        _host.AddShortcut(Key.F, KeyModifiers.Control, "Ctrl+F", "详情·查找字节", OpenFind);
        _host.AddShortcut(Key.F3, KeyModifiers.None, "F3", "详情·下一处命中", FindNext);
        _host.AddShortcut(Key.Escape, KeyModifiers.None, "Esc", "详情·关闭浮动条", CloseTransient);
        var note = new Border
        {
            Background = palette.SurfaceAlt,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 8),
            ClipToBounds = true,
            Child = noteGrid,
        };

        _copyLabel = Ui.Text("复制详情", 10.5, palette.Muted);
        var copy = Ui.Clickable(
            _copyLabel,
            () => _ = _host.RunSafeAsync(CopyAsync),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        copy.Margin = new Thickness(0, 0, 6, 0);
        _exportButton = Ui.Clickable(
            Ui.Text("导出 .bin", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(ExportBytesAsync),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        _exportButton.Margin = new Thickness(0, 0, 6, 0);
        _exportButton.IsVisible = false;
        var actions = Ui.HStack(6);
        actions.Children.Add(copy);
        actions.Children.Add(_exportButton);

        if (compact)
        {
            // 底部坞改上下竖排：标题与动作同一行、标签一行、键值并排三行，下方协议树 / 字节占满剩余高度。
            // （原先左列 348 元信息 + 右列视图：坞变高后左列下方大片空白，视图区也被挤在右半边。）
            var titleRow = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
            };
            titleRow.Children.Add(_title);
            Grid.SetColumn(actions, 1);
            actions.VerticalAlignment = VerticalAlignment.Center;
            titleRow.Children.Add(actions);
            _content = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
                RowSpacing = 6,
                Children = { titleRow, _tags, kv, note },
            };
            Grid.SetRow(_tags, 1);
            Grid.SetRow(kv, 2);
            Grid.SetRow(note, 3);
        }
        else
        {
            _content = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
                RowSpacing = 10,
                Children = { _title, _tags, kv, note, actions },
            };
            Grid.SetRow(_tags, 1);
            Grid.SetRow(kv, 2);
            Grid.SetRow(note, 3);
            Grid.SetRow(actions, 4);
        }

        var emptyIcon = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(21),
            Background = palette.SurfaceAlt,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Viewbox
            {
                Width = 22,
                Height = 22,
                Child = Ui.Icon("pulse", 22, palette.Muted),
            },
        };
        _empty = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                emptyIcon,
                Ui.Text("选择一条包查看详情", 12.5, palette.Text, FontWeight.SemiBold),
                new TextBlock
                {
                    Text = "五元组、处理结论、协议树与原始字节；选中包后自动读取。",
                    FontSize = 11,
                    Foreground = palette.Muted,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = 200,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            },
        };

        var body = new Grid { Children = { _content, _empty } };
        _content.IsVisible = false;

        _footer = Ui.Text("详情 · 网卡通道", 10.5, palette.Muted);
        var footerRow = Ui.HStack(5);
        footerRow.Children.Add(Ui.Icon("cube", 11, palette.Muted));
        footerRow.Children.Add(_footer);

        Root = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            ClipToBounds = true,
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                Children = { body, footerRow },
            },
        };
        Grid.SetRow(footerRow, 1);
        footerRow.Margin = new Thickness(0, 8, 0, 0);
    }

    /// <summary>面板根控件。</summary>
    public Border Root { get; }

    /// <summary>当前显示的包。</summary>
    public PacketRowDto? Current { get; private set; }

    /// <summary>设置面板底部通道说明。</summary>
    /// <param name="text">通道文本（如「网卡通道」「应用通道」）。</param>
    public void SetChannel(string text)
    {
        _channelText = text;
        _footer.Text = $"详情 · {_channelText}";
    }

    /// <summary>显示空态。</summary>
    public void ShowEmpty()
    {
        Current = null;
        _hexGeneration++;
        _hexLoadedId = null;
        _windowOffset = 0;
        _dump = null;
        _hex.Clear();
        _hexInfo.Text = string.Empty;
        _hexStatus.IsVisible = false;
        _hexStatus.Text = string.Empty;
        ResetFind();
        ResetNotes();
        _content.IsVisible = false;
        _empty.IsVisible = true;
    }

    /// <summary>显示指定包的基本信息（协议树由 <see cref="SetDetail(string)"/> 或 <see cref="SetDetail(PacketDetailDto?, string)"/> 另行更新）。</summary>
    /// <param name="packet">包 DTO。</param>
    public void ShowPacket(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        Current = packet;
        _hexGeneration++;
        _hexLoadedId = null;
        _windowOffset = 0;
        _dump = null;
        _hex.Clear();
        _hexInfo.Text = string.Empty;
        _hexStatus.Text = string.Empty;
        ResetFind();
        ResetNotes();
        var palette = Ui.P;
        _empty.IsVisible = false;
        _content.IsVisible = true;
        _title.Text = $"包 #{packet.Sequence}";

        var label = TrafficAnalysis.ProtoLabel(packet);
        _tags.Children.Clear();
        _tags.Children.Add(Ui.ProtoTag(label, TrafficAnalysis.ProtoKeyOf(label)));
        _tags.Children.Add(Ui.ProtoTag(TrafficAnalysis.VerdictLabel(packet.Verdict), TrafficAnalysis.VerdictTagKey(TrafficAnalysis.VerdictKey(packet.Verdict))));
        _tags.Children.Add(Ui.Tag(packet.Direction switch
        {
            PacketDirection.Outbound => "发送",
            PacketDirection.Inbound => "接收",
            _ => "方向未知",
        }, palette.TagSlateBg, palette.TagSlateFg, 9.5, 17, 3));

        _time.Text = packet.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff");
        _flow.Text = packet.Flow ?? "—";
        _length.Text = $"{packet.CapturedLength} B（原始 {packet.OriginalLength} B）";
        _direction.Text = packet.Direction switch
        {
            PacketDirection.Outbound => "发送（Outbound）",
            PacketDirection.Inbound => "接收（Inbound）",
            _ => "未知",
        };
        _verdict.Text = $"{TrafficAnalysis.VerdictLabel(packet.Verdict)}（{packet.Verdict}）";
        _experts.Text = packet.ExpertCount == 0 ? "无" : $"{packet.ExpertCount} 条";
        ShowFallback("正在读取协议树…");
        _ = _host.RunSafeAsync(() => LoadNotesAsync(packet));
        if (_hexMode)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet));
        }
    }

    /// <summary>更新协议树文本（无结构化详情时使用）。</summary>
    /// <param name="text">协议树文本。</param>
    public void SetDetail(string text) => ShowFallback(text);

    /// <summary>更新协议树：有结构化详情时渲染可折叠树，否则回落到文本。</summary>
    /// <param name="detail">包详情 DTO；为空表示只有文本。</param>
    /// <param name="fallback">回落文本（结构化详情不可用或为纯提示时显示）。</param>
    public void SetDetail(PacketDetailDto? detail, string fallback)
    {
        if (detail?.Root is null)
        {
            ShowFallback(fallback);
            return;
        }

        _detailText = fallback;
        _detail.Text = fallback;
        _tree.Show(detail);
        _tree.IsVisible = true;
        _detail.IsVisible = false;
        _treeTools.IsVisible = true;
    }

    /// <summary>回到纯文本文案（空态 / 读取中 / 失败提示）。</summary>
    /// <param name="text">提示文本。</param>
    private void ShowFallback(string text)
    {
        _detailText = string.IsNullOrWhiteSpace(text) ? "（无协议树）" : text;
        _detail.Text = _detailText;
        _tree.Clear();
        _tree.IsVisible = false;
        _detail.IsVisible = true;
        _treeTools.IsVisible = false;
    }

    /// <summary>切到协议树视图（面板工作台「详情」面板用）。</summary>
    public void ShowTree() => SetHexMode(false);

    /// <summary>切到字节视图（面板工作台「封包」面板用）。</summary>
    public void ShowHex() => SetHexMode(true);

    private void SetHexMode(bool hex)
    {
        if (_hexMode == hex)
        {
            return;
        }

        _hexMode = hex;
        var palette = Ui.P;
        _detailScroll.IsVisible = !hex;
        _hexScroll.IsVisible = hex;
        _rowBar.IsVisible = hex;
        ApplyFindVisibility();
        _tabTreeLabel.Foreground = hex ? palette.Muted : palette.Text;
        _tabTreeLabel.FontWeight = hex ? FontWeight.Normal : FontWeight.SemiBold;
        _tabHexLabel.Foreground = hex ? palette.Text : palette.Muted;
        _tabHexLabel.FontWeight = hex ? FontWeight.SemiBold : FontWeight.Normal;
        _copyLabel.Text = hex ? "复制字节" : "复制详情";
        _exportButton.IsVisible = hex;
        _hexInfo.Text = string.Empty;
        UpdateHexStatus();
        UpdateLegend();
        UpdateNotes();
        if (hex && Current is { } packet && _hexLoadedId != packet.Id)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet));
        }
    }

    private async Task LoadHexAsync(PacketRowDto packet)
    {
        var generation = ++_hexGeneration;
        _hexInfo.Text = "读取字节…";
        var dto = await _loadHex(packet.Id, _source, _windowOffset).ConfigureAwait(true);
        if (generation != _hexGeneration || !ReferenceEquals(Current, packet))
        {
            return;
        }

        if (dto is null)
        {
            _hexLoadedId = null;
            _dump = null;
            _regions = [];
            _windowPrev.IsVisible = false;
            _windowNext.IsVisible = false;
            _hex.SetMessage("（读取字节失败）");
            _hexInfo.Text = "读取失败";
            _hexStatus.Text = string.Empty;
            UpdateLegend();
            return;
        }

        _hexLoadedId = packet.Id;
        _hex.ClearSelection();
        _hexScroll.Offset = new Vector(0, 0);
        _regions = dto.Regions ?? [];
        if (dto.Unavailable)
        {
            // B4：来源不可用时只给原因，不显示伪数据
            _dump = null;
            _regions = [];
            _hex.SetMessage($"（{SourceLabel(_source)} 不可用）\n{dto.SourceNote ?? "该来源暂不可用。"}");
            _hexInfo.Text = "不可用";
            _windowPrev.IsVisible = false;
            _windowNext.IsVisible = false;
            _hexStatus.IsVisible = true;
            _hexStatus.Text = dto.SourceNote ?? string.Empty;
            ResetFind();
            UpdateLegend();
            return;
        }

        _dump = HexDumpFormatter.Build(dto.Hex, _bytesPerRow, _encoding, _upperCase, _offsetBase);
        ApplyHexText();
        UpdateLegend();
        _windowOffset = dto.Offset;
        _windowPrev.IsVisible = dto.Offset > 0;
        _windowNext.IsVisible = dto.Truncated;
        var windowBytes = dto.Hex.Length == 0 ? 0 : (dto.Hex.Length + 1) / 3;
        var total = dto.TotalBytes <= windowBytes
            ? $"共 {dto.TotalBytes} B"
            : $"窗口 0x{dto.Offset:X4}–0x{dto.Offset + windowBytes - 1:X4} · 共 {dto.TotalBytes} B";
        _hexInfo.Text = dto.SourceNote is { Length: > 0 } note ? $"{note} · {total}" : total;
        RunFind(reset: false);
        UpdateHexStatus();
        AutoFitHex();
    }

    /// <summary>翻到上一个 / 下一个窗口（§24.2（10））：清空选区与查找后重读该窗口字节。</summary>
    /// <param name="direction">-1 上一窗，1 下一窗。</param>
    private async Task ShiftWindowAsync(int direction)
    {
        if (Current is not { } packet)
        {
            return;
        }

        _windowOffset = Math.Max(0, _windowOffset + (direction * HexDumpFormatter.MaxBytes));
        _hex.ClearSelection();
        ResetFind();
        await LoadHexAsync(packet).ConfigureAwait(true);
    }

    /// <summary>切换字节来源（§24.2（2））：清空选区、重读当前包的该来源字节，不可用时只显示原因。</summary>
    /// <param name="source">目标来源。</param>
    private void SetSource(ByteViewSource source)
    {
        if (_source == source)
        {
            return;
        }

        _source = source;
        _windowOffset = 0;
        StyleSourceChips();
        _dump = null;
        _regions = [];
        _hex.ClearSelection();
        ResetFind();
        ResetNotes();
        UpdateLegend();
        if (Current is { } packet)
        {
            _ = _host.RunSafeAsync(() => LoadNotesAsync(packet));
            if (_hexMode)
            {
                _ = _host.RunSafeAsync(() => LoadHexAsync(packet));
            }
        }
    }

    private static string SourceLabel(ByteViewSource source) => source switch
    {
        ByteViewSource.RawFrame => "原始帧",
        ByteViewSource.TransportPayload => "载荷",
        ByteViewSource.ReassembledStream => "重组流",
        ByteViewSource.DecryptedAppLayer => "明文",
        _ => "改包预览",
    };

    /// <summary>切换每行字节数（8 / 16 / 32）：手动选择后锁定，不再随面板宽度自动换档。</summary>
    /// <param name="bytesPerRow">每行字节数。</param>
    private void SetBytesPerRow(int bytesPerRow)
    {
        _bytesPerRowPinned = true;
        if (_bytesPerRow == bytesPerRow)
        {
            StyleRowChips();
            return;
        }

        _bytesPerRow = bytesPerRow;
        StyleRowChips();
        Rebuild();
    }

    /// <summary>切换文本列编码（Auto / ASCII / UTF-8 / Latin-1）。</summary>
    /// <param name="encoding">目标编码。</param>
    private void SetEncoding(ByteTextEncoding encoding)
    {
        if (_encoding == encoding)
        {
            return;
        }

        _encoding = encoding;
        StyleRowChips();
        Rebuild();
    }

    private void ToggleCase()
    {
        _upperCase = !_upperCase;
        StyleRowChips();
        Rebuild();
    }

    /// <summary>切换偏移列基数（16 / 10，十进制右对齐、宽度不变）。</summary>
    /// <param name="offsetBase">16 或 10。</param>
    private void SetOffsetBase(int offsetBase)
    {
        if (_offsetBase == offsetBase)
        {
            return;
        }

        _offsetBase = offsetBase;
        StyleRowChips();
        Rebuild();
    }

    /// <summary>按当前档位（每行字节 / 编码 / 大小写 / 偏移基数）重建转储并重算命中。</summary>
    private void Rebuild()
    {
        if (_dump is not { } dump)
        {
            return;
        }

        _dump = HexDumpFormatter.Build(dump.Bytes, _bytesPerRow, _encoding, _upperCase, _offsetBase);
        ApplyHexText();
        RunFind(reset: false);
        UpdateHexStatus();
        AutoFitHex();
    }

    /// <summary>
    /// 字节区宽度自适应：未手动选过档位时按可用宽度挑 32 / 16 / 8（能完整放下的最大档），
    /// 再让字号缩放到整行落在容器内，避免放大或窄坞时字节内容横向溢出、互相压住。
    /// </summary>
    private void AutoFitHex()
    {
        var width = _hexScroll.Bounds.Width;
        if (width <= 40)
        {
            return;
        }

        var usable = width - 24; // 纵向滚动条 + 内边距余量
        if (!_bytesPerRowPinned)
        {
            var fit = HexViewLayout.FitBytesPerRow(usable, _hex.CharWidth);
            if (fit != _bytesPerRow)
            {
                _bytesPerRow = fit;
                StyleRowChips();
                Rebuild();
            }
        }

        _hex.FitWidth(usable);
    }

    /// <summary>开关协议分区色带（§24.2（4））：关闭即回到纯文本转储。</summary>
    private void ToggleBand()
    {
        _bandOn = !_bandOn;
        StyleRowChips();
        ApplyHexText();
        UpdateLegend();
    }

    /// <summary>
    /// 更新字节区：把协议分区色带与备注下划线按字符区间算好交给虚拟化控件（两列合并排序），
    /// 控件只按可见行切片绘制；选区与查找映射仍按转储文本字符索引。
    /// </summary>
    private void ApplyHexText()
    {
        if (_dump is not { } dump)
        {
            return;
        }

        // 两列各出片段后按字符位置合并（行内 Hex 在前、文本在后，跨行交错，必须排序）
        IReadOnlyList<HexSegment> bands = _bandOn
            ? [.. HexDumpFormatter.Band(dump, _regions)
                .Concat(HexDumpFormatter.Band(dump, _regions, textColumn: true))
                .OrderBy(segment => segment.Start)]
            : [];
        IReadOnlyList<HexMark> marks = _notes.Count > 0
            ? [.. HexDumpFormatter.Marks(dump, _notes.Select(static note => note.Anchor.Range))
                .Concat(HexDumpFormatter.Marks(dump, _notes.Select(static note => note.Anchor.Range), textColumn: true))
                .OrderBy(mark => mark.Start)]
            : [];
        _hex.SetDump(dump, bands, marks);
    }

    /// <summary>底部图例（§24.2（4））：按实际分区列出色块与字节区间，点击即选中该段并滚动过去。</summary>
    private void UpdateLegend()
    {
        _legend.Children.Clear();
        var show = _hexMode && _bandOn && _dump is not null && _regions.Count > 0;
        _legend.IsVisible = show;
        if (!show)
        {
            return;
        }

        foreach (var region in _regions)
        {
            var row = Ui.HStack(3);
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(2),
                Background = BandBrush(region.Kind),
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(Ui.Text($"{RegionLabel(region.Kind)} {RangeText(region)}", 9, Ui.P.Muted, mono: true));
            var chip = Ui.Clickable(row, () => SelectRegion(region), radius: 4, padding: new Thickness(3, 1, 3, 1));
            chip.Margin = new Thickness(0, 0, 8, 2);
            _legend.Children.Add(chip);
        }
    }

    /// <summary>点图例：选中该分区的字节并滚到其所在行。</summary>
    private void SelectRegion(ByteRegion region) => SelectBytes(region.Offset, region.Length);

    /// <summary>备注按窗口对齐：返回包含该偏移的那一窗起点（跨窗备注跳转用）。</summary>
    /// <param name="offset">来源内 0 起的字节偏移。</param>
    public static int WindowStartFor(int offset) => offset / HexDumpFormatter.MaxBytes * HexDumpFormatter.MaxBytes;

    /// <summary>
    /// 跳到备注所在字节（§24.2 跨窗备注跳转）：备注锚点是「来源 0 起」的绝对偏移，
    /// 不在当前窗口内时先翻到包含它的那一窗，再换算成窗口内偏移选中。
    /// </summary>
    /// <param name="note">目标备注。</param>
    private async Task SelectNoteAsync(PacketNote note)
    {
        var relative = note.Anchor.Offset - _windowOffset;
        if (_dump is null || relative < 0 || relative >= _dump.Bytes.Length)
        {
            if (Current is not { } packet)
            {
                return;
            }

            _windowOffset = WindowStartFor(note.Anchor.Offset);
            _hex.ClearSelection();
            ResetFind();
            await LoadHexAsync(packet).ConfigureAwait(true);
            relative = note.Anchor.Offset - _windowOffset;
        }

        SelectBytes(relative, note.Anchor.Length);
    }

    /// <summary>逐字节悬停提示（§24.2（4））：指针所在字节的偏移 / 十六进制 / 协议分区 / 字符；空白与表头上清空。</summary>
    private void OnHexPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dump is not { } dump)
        {
            return;
        }

        var tip = _hex.TryGetByteAt(e.GetPosition(_hex), out var index)
            ? HoverTip(dump, index)
            : null;
        if (!string.Equals(ToolTip.GetTip(_hex) as string, tip, StringComparison.Ordinal))
        {
            ToolTip.SetTip(_hex, tip);
        }
    }

    /// <summary>悬停提示文本：偏移（随基数）· 十六进制 · 协议分区 · 可打印字符。</summary>
    private string HoverTip(HexDump dump, int index)
    {
        var value = dump.Bytes[index];
        var offset = _offsetBase == 16 ? $"0x{index:X}" : index.ToString();
        var region = _regions.FirstOrDefault(item => index >= item.Offset && index < item.Offset + item.Length);
        var scope = region is null ? string.Empty : $" · {RegionLabel(region.Kind)}";
        var text = value is >= 0x20 and < 0x7F ? $"「{(char)value}」" : "不可打印";
        return $"{offset} · {HexFormat.ToHex(dump.Bytes.AsSpan(index, 1), _upperCase)}{scope} · {text}";
    }

    /// <summary>选中指定字节区间并滚动到其所在行（图例与备注 chip 共用）。</summary>
    /// <param name="offset">起始偏移（当前来源 0 起）。</param>
    /// <param name="length">字节数。</param>
    private void SelectBytes(int offset, int length)
    {
        if (_dump is not { } dump || !HexDumpFormatter.TrySelectRange(dump, offset, length, out var start, out var end))
        {
            return;
        }

        _hex.SetSelection(start, end);
        ScrollToRow(offset / _bytesPerRow);
        UpdateHexStatus();
    }

    private string RangeText(ByteRegion region) => RangeText(new ByteRange(region.Offset, region.Length));

    /// <summary>偏移区间文本（随偏移基数显示；备注 chips 与编辑条共用）。</summary>
    /// <param name="range">字节区间。</param>
    private string RangeText(ByteRange range)
    {
        var last = range.Offset + range.Length - 1;
        return _offsetBase == 16
            ? $"0x{range.Offset:X}–0x{last:X}"
            : $"{range.Offset}–{last}";
    }

    private static string RegionLabel(ByteRegionKind kind) => kind switch
    {
        ByteRegionKind.Link => "链路",
        ByteRegionKind.Network => "网络",
        ByteRegionKind.Transport => "传输",
        ByteRegionKind.App => "应用",
        _ => "填充",
    };

    /// <summary>协议分区色带画刷（字节视图渲染与图例共用）。</summary>
    /// <param name="kind">分区类型。</param>
    internal static IBrush BandBrush(ByteRegionKind kind) => kind switch
    {
        ByteRegionKind.Link => Ui.P.TagSlateBg,
        ByteRegionKind.Network => Ui.P.TagBlueBg,
        ByteRegionKind.Transport => Ui.P.TagAmberBg,
        ByteRegionKind.App => Ui.P.TagGreenBg,
        _ => Ui.P.TagPurpleBg,
    };

    /// <summary>按当前状态高亮每行字节 / 编码 / 大小写 / 偏移基数芯片。</summary>
    private void StyleRowChips()
    {
        foreach (var (size, label) in _rowLabels)
        {
            StyleChip(label, size == _bytesPerRow);
        }

        foreach (var (encoding, label) in _encodingLabels)
        {
            StyleChip(label, encoding == _encoding);
        }

        foreach (var (offsetBase, label) in _offsetLabels)
        {
            StyleChip(label, offsetBase == _offsetBase);
        }

        StyleChip(_caseLabel, _upperCase);
        StyleChip(_bandLabel, _bandOn);
        StyleSourceChips();
    }

    /// <summary>按当前来源高亮来源芯片。</summary>
    private void StyleSourceChips()
    {
        foreach (var (source, label) in _sourceLabels)
        {
            StyleChip(label, source == _source);
        }
    }

    private static void StyleChip(TextBlock label, bool on)
    {
        label.Foreground = on ? Ui.P.AccentText : Ui.P.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }

    /// <summary>
    /// 芯片行容器：WrapPanel 在坞宽不足时自动换行（原单行 StackPanel 只横向溢出，被父级裁掉后看着像重叠）。
    /// </summary>
    private static WrapPanel ChipRow() => Ui.WrapStack();

    private void ResetFind()
    {
        _find = new HexFindResult([], 0, false);
        _findIndex = -1;
        _findCount.Text = string.Empty;
    }

    /// <summary>按当前查询重算命中；<paramref name="reset"/> 为 true 时回到第一处命中。</summary>
    /// <param name="reset">是否重置到第一处。</param>
    private void RunFind(bool reset)
    {
        _find = HexDumpFormatter.Find(_dump, _findInput.Text);
        if (reset || _findIndex >= _find.Offsets.Count)
        {
            _findIndex = _find.Offsets.Count > 0 ? 0 : -1;
        }

        UpdateFindLabel();
        if (_findIndex >= 0)
        {
            SelectHit(_find.Offsets[_findIndex]);
        }
    }

    /// <summary>上一处 / 下一处（循环回绕）。</summary>
    /// <param name="delta">-1 上一处，+1 下一处。</param>
    private void StepFind(int delta)
    {
        if (_find.Offsets.Count == 0)
        {
            return;
        }

        _findIndex = ((_findIndex + delta) % _find.Offsets.Count + _find.Offsets.Count) % _find.Offsets.Count;
        UpdateFindLabel();
        SelectHit(_find.Offsets[_findIndex]);
    }

    /// <summary>Ctrl+F：切到字节视图并打开查找条（未选中包 / 不在当前页时不响应；字节异步载入后会重算命中）。</summary>
    /// <returns>是否已打开。</returns>
    public bool OpenFind()
    {
        if (!Root.IsEffectivelyVisible || Current is null)
        {
            return false;
        }

        if (!_hexMode)
        {
            SetHexMode(true);
        }

        _findOpen = true;
        ApplyFindVisibility();
        _findInput.Focus();
        _findInput.SelectAll();
        return true;
    }

    /// <summary>F3：下一处命中（循环回绕）；查找条没打开时先打开。</summary>
    /// <returns>是否已响应。</returns>
    public bool FindNext()
    {
        if (!_findOpen)
        {
            return OpenFind();
        }

        StepFind(1);
        return true;
    }

    /// <summary>Esc：关闭查找条并清空选区。</summary>
    /// <returns>是否已响应（未打开时返回 <c>false</c>，避免吞掉别处的 Esc）。</returns>
    public bool CloseFind()
    {
        if (!_findOpen)
        {
            return false;
        }

        _findOpen = false;
        ApplyFindVisibility();
        _hex.ClearSelection();
        UpdateHexStatus();
        return true;
    }

    /// <summary>查找条只在字节视图且已用 Ctrl+F 打开时显示。</summary>
    private void ApplyFindVisibility() => _findBar.IsVisible = _hexMode && _findOpen;

    private void UpdateFindLabel()
    {
        var count = _find.Offsets.Count;
        _findCount.Text = count > 0
            ? $"{_findIndex + 1}/{count}{(_find.Truncated ? "+" : string.Empty)}"
            : string.IsNullOrWhiteSpace(_findInput.Text) ? string.Empty : "0 结果";
    }

    /// <summary>选中一处命中并滚动到该行（Hex 列同步高亮）。</summary>
    /// <param name="offset">命中字节偏移。</param>
    private void SelectHit(int offset)
    {
        if (_dump is not { } dump || !HexDumpFormatter.TrySelectRange(dump, offset, _find.Length, out var start, out var end))
        {
            return;
        }

        _hex.SetSelection(start, end);
        UpdateHexStatus();
        ScrollToRow(offset / dump.BytesPerRow);
    }

    /// <summary>把指定数据行滚到视口顶部（按虚拟化控件的固定行高换算，避免按文本块高度估算漂移）。</summary>
    /// <param name="row">数据行序号（0 起）。</param>
    private void ScrollToRow(int row)
    {
        if (_dump is null || _hex.Bounds.Height <= 0)
        {
            return;
        }

        _hexScroll.Offset = new Vector(_hexScroll.Offset.X, Math.Max(0, _hex.OffsetForRow(row)));
    }

    /// <summary>Esc：先关备注编辑条、再关查找条（§24.2（11）逐层关闭）；都没打开时让位给后续处理器。</summary>
    /// <returns>是否已响应。</returns>
    public bool CloseTransient() => CloseNoteEditor() || CloseFind();

    /// <summary>清空当前包的备注（换包 / 换来源 / 空态）。</summary>
    private void ResetNotes()
    {
        _notesGeneration++;
        _notes = [];
        _noteEditor.IsVisible = false;
        _noteHint.Text = string.Empty;
        UpdateNotes();
        ApplyHexText();
    }

    /// <summary>按「包 + 来源」重新载入备注；期间换了包或来源就丢弃这次结果。</summary>
    /// <param name="packet">当前包。</param>
    private async Task LoadNotesAsync(PacketRowDto packet)
    {
        var generation = ++_notesGeneration;
        var source = _source;
        var notes = await _loadNotes(packet.Id, source).ConfigureAwait(true);
        if (generation != _notesGeneration || !ReferenceEquals(Current, packet) || source != _source)
        {
            return;
        }

        _notes = notes;
        UpdateNotes();
        ApplyHexText();
    }

    /// <summary>渲染备注区：一个「＋ 选区备注」入口 + 每条备注一个 chip（点即选中并滚动）。</summary>
    private void UpdateNotes()
    {
        _noteChips.Children.Clear();
        _noteArea.IsVisible = _hexMode;
        _noteChips.IsVisible = _hexMode;
        if (!_hexMode)
        {
            return;
        }

        var add = Ui.Clickable(Ui.Text("＋ 选区备注", 9.5, Ui.P.Muted), OpenNoteEditor, radius: 999, padding: new Thickness(5, 1, 5, 1));
        add.Margin = new Thickness(0, 0, 6, 2);
        _noteChips.Children.Add(add);
        foreach (var note in _notes)
        {
            var current = note;
            var row = Ui.HStack(3);
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(Ui.Text(RangeText(current.Anchor.Range), 9, Ui.P.AccentText, mono: true));
            row.Children.Add(Ui.Text("·", 9, Ui.P.Muted));
            row.Children.Add(Ui.Text(Summary(current.Text), 9, Ui.P.Text, ellipsis: true));
            var select = Ui.Clickable(row, () => _ = _host.RunSafeAsync(() => SelectNoteAsync(current)), radius: 4, padding: new Thickness(4, 1, 4, 1));
            var delete = Ui.Clickable(Ui.Text("×", 10, Ui.P.Muted), () => _ = _host.RunSafeAsync(() => RemoveNoteAsync(current)), radius: 4, padding: new Thickness(4, 0, 2, 0));
            var chip = Ui.HStack(2);
            chip.Children.Add(select);
            chip.Children.Add(delete);
            chip.Margin = new Thickness(0, 0, 6, 2);
            _noteChips.Children.Add(chip);
        }
    }

    /// <summary>删除一条备注（chip 的 ×）；失败在状态条回显原因，成功后重读本包本来源的备注。</summary>
    /// <param name="note">要删除的备注。</param>
    private async Task RemoveNoteAsync(PacketNote note)
    {
        if (Current is not { } packet)
        {
            return;
        }

        if (await _removeNote(note).ConfigureAwait(true) is { } error)
        {
            _hexStatus.Text = error;
            return;
        }

        await LoadNotesAsync(packet).ConfigureAwait(true);
    }

    /// <summary>别处改了备注（应用事件 NoteChanged）：只有命中当前包与当前来源才重读，无关变更不打扰。</summary>
    /// <param name="change">变更事件（包 + 来源 + 新增/删除）。</param>
    public void RefreshNotes(NoteChanged change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (Current is not { } packet || change.PacketId != packet.Id || change.Source != _source)
        {
            return;
        }

        _ = _host.RunSafeAsync(() => LoadNotesAsync(packet));
    }

    /// <summary>备注摘要：单行化并截到 24 字符（chip 只做定位，不抢宽度）。</summary>
    /// <param name="text">备注文本。</param>
    private static string Summary(string text)
    {
        var flat = text.ReplaceLineEndings(" ").Trim();
        return flat.Length <= 24 ? flat : $"{flat[..24]}…";
    }

    /// <summary>打开备注编辑条：无选区时只提示，不弹输入框。</summary>
    private void OpenNoteEditor()
    {
        if (_dump is not { Bytes.Length: > 0 } dump || !HasHexSelection ||
            !HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length))
        {
            _hexStatus.Text = "先在字节区拖选一段字节（或字符），再添加备注";
            return;
        }

        _noteRange = new ByteRange(offset + _windowOffset, length);
        _noteScope.Text = $"选区 {RangeText(_noteRange)}（{length} B）";
        _noteInput.Text = string.Empty;
        _noteHint.Text = string.Empty;
        _noteEditor.IsVisible = true;
        _noteInput.Focus();
    }

    /// <summary>保存备注：失败保留草稿与原因（<c>STO-2005</c> 由用例给出），成功刷新 chips。</summary>
    private async Task SaveNoteAsync()
    {
        if (!_noteEditor.IsVisible || Current is not { } packet)
        {
            return;
        }

        var text = _noteInput.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            _noteHint.Text = "备注不能为空";
            return;
        }

        if (await _addNote(new NoteAnchor(packet.Id, _source, _noteRange), text).ConfigureAwait(true) is { } error)
        {
            _noteHint.Text = error;
            return;
        }

        CloseNoteEditor();
        await LoadNotesAsync(packet).ConfigureAwait(true);
    }

    /// <summary>关闭备注编辑条并丢弃草稿（Esc / 取消）。</summary>
    /// <returns>是否原本是打开的。</returns>
    private bool CloseNoteEditor()
    {
        if (!_noteEditor.IsVisible)
        {
            return false;
        }

        _noteEditor.IsVisible = false;
        _noteInput.Text = string.Empty;
        _noteHint.Text = string.Empty;
        return true;
    }

    /// <summary>选区信息条：偏移区间、长度、十六进制与文本片段（无选区时显示提示）。</summary>
    private void UpdateHexStatus()
    {
        _hexStatus.IsVisible = _hexMode;
        if (!_hexMode)
        {
            return;
        }

        if (_dump is not { Bytes.Length: > 0 } dump)
        {
            _hexStatus.Text = string.Empty;
            return;
        }

        if (!HasHexSelection || !HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length))
        {
            _hexStatus.Text = $"共 {dump.Bytes.Length} B · 拖选字节查看偏移与文本";
            _copyLabel.Text = "复制字节";
            return;
        }

        var slice = dump.Bytes.AsSpan(offset, length);
        var hex = HexFormat.ToHex(slice[..Math.Min(8, slice.Length)], _upperCase);
        var text = HexFormat.ToText(slice[..Math.Min(20, slice.Length)], ByteTextEncoding.Auto, out _, out _).TrimEnd();
        var abs = offset + _windowOffset;
        var range = _offsetBase == 10
            ? $"{abs}–{abs + length - 1}"
            : $"0x{abs:x4}–0x{abs + length - 1:x4}";
        _hexStatus.Text =
            $"偏移 {range} · {length} B · {hex}{(slice.Length > 8 ? " …" : string.Empty)} · 文本「{(text.Length == 0 ? "—" : text)}」";
        _copyLabel.Text = "复制选中字节";
    }

    /// <summary>字节区右键：有选区时弹「载荷选区」菜单（§24.2）；无选区不弹（与工具条一致）。</summary>
    private void OnHexPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_hexMode || !HasHexSelection ||
            e.GetCurrentPoint(_hex).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed)
        {
            return;
        }

        e.Handled = true;
        _ = _host.RunSafeAsync(ShowPayloadMenuAsync);
    }

    /// <summary>
    /// 载荷选区菜单：目标 = 包 + 字节区间，项来自 <c>ShowContextMenuUseCase</c>，
    /// 本坞只落地能执行的命令（打开字节视图 / 查找 / 复制各种格式 / 选区备注）。
    /// </summary>
    private async Task ShowPayloadMenuAsync()
    {
        if (_host.ContextMenus is not { } menus || Current is not { } packet || _dump is not { } dump ||
            !HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length))
        {
            return;
        }

        var selection = new ByteSelection(offset + _windowOffset, length);
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["writable"] = "true",
            ["viewerOpen"] = "true",
        };
        var target = new ContextMenuTarget(
            ContextMenuTargetKind.PacketPayloadSelection,
            PacketId: packet.Id,
            Selection: selection,
            Attributes: attributes);
        var result = await menus.ExecuteAsync(new ShowContextMenuCommand(target)).ConfigureAwait(true);
        if (!result.IsSuccess || result.Value is not { } model)
        {
            _host.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "载荷菜单不可用：" + (result.Error?.Message ?? "未返回菜单模型"));
            return;
        }

        var items = model.Items.Where(item => PayloadSupported(item.CommandId)).ToList();
        // 载荷导出（模型里没有对应命令）作为附加项保留，避免右键入口去掉后这段能力无处可达。
        items.Add(new ContextMenuItem("payload.export.bin", "导出选中字节 .bin", ContextMenuSection.Export));
        items.Add(new ContextMenuItem("payload.export.payload", "导出包载荷 .bin", ContextMenuSection.Export, 1));
        if (await ContextMenuView.ShowAsync(_hex, items).ConfigureAwait(true) is not { } commandId)
        {
            return;
        }

        var bytes = dump.Bytes.AsSpan(offset, length).ToArray();
        switch (commandId)
        {
            case "payload.binary.open":
                ShowHex();
                break;
            case "payload.find.next":
                _findInput.Text = HexFormat.ToHex(bytes, _upperCase);
                RunFind(reset: true);
                break;
            case "viewer.find.open":
                OpenFind();
                break;
            case "payload.copy.hex":
                await _host.CopyAsync(HexFormat.ToHex(bytes, _upperCase)).ConfigureAwait(true);
                break;
            case "payload.copy.hex.offsets":
                await _host.CopyAsync(HexWithOffsets(bytes, offset + _windowOffset)).ConfigureAwait(true);
                break;
            case "payload.copy.text":
                await _host.CopyAsync(Encoding.UTF8.GetString(bytes)).ConfigureAwait(true);
                break;
            case "payload.copy.carray":
                await _host.CopyAsync(HexFormat.ToCArray(bytes)).ConfigureAwait(true);
                break;
            case "payload.copy.base64":
                await _host.CopyAsync(Convert.ToBase64String(bytes)).ConfigureAwait(true);
                break;
            case "payload.note.add":
                OpenNoteEditor();
                break;
            case "payload.export.bin":
                await ExportBytesAsync().ConfigureAwait(true);
                break;
            case "payload.export.payload":
                await ExportPayloadAsync(PayloadExportFormat.Raw).ConfigureAwait(true);
                break;
        }
    }

    /// <summary>本坞能执行的载荷选区命令（字段帮助需知识面板、改包草案需规则通道，暂不呈现）。</summary>
    private static bool PayloadSupported(string commandId) => commandId is
        "payload.binary.open" or "payload.find.next" or "viewer.find.open" or
        "payload.copy.hex" or "payload.copy.hex.offsets" or "payload.copy.text" or
        "payload.copy.carray" or "payload.copy.base64" or "payload.note.add";

    /// <summary>带偏移的 Hex 文本（每行 16 字节，行首绝对偏移）。</summary>
    private string HexWithOffsets(byte[] bytes, int start)
    {
        var builder = new System.Text.StringBuilder(bytes.Length * 4);
        for (var i = 0; i < bytes.Length; i += 16)
        {
            var line = bytes.AsSpan(i, Math.Min(16, bytes.Length - i));
            builder.Append(Convert.ToString(start + i, 16).PadLeft(4, '0')).Append(": ");
            builder.Append(HexFormat.ToHex(line, _upperCase));
            builder.Append('\n');
        }

        return builder.ToString().TrimEnd('\n');
    }

    /// <summary>复制当前视图：字节视图下复制选区十六进制（无选区则整份转储），协议树视图复制树文本。</summary>
    private Task CopyAsync()
    {
        if (!_hexMode)
        {
            return _host.CopyAsync(_detailText);
        }

        var dump = _dump;
        if (dump is not null && HasHexSelection && HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length))
        {
            return _host.CopyAsync(HexFormat.ToHex(dump.Bytes.AsSpan(offset, length), _upperCase));
        }

        return _host.CopyAsync(_dump?.Text ?? string.Empty);
    }

    /// <summary>导出当前字节窗口（有选区则只导出选中字节）为 <c>.bin</c>；来源不可用时不动作（§24.2 B2/B4）。</summary>
    private async Task ExportBytesAsync()
    {
        if (_dump is not { Bytes.Length: > 0 } dump)
        {
            return;
        }

        var bytes = HasHexSelection && HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length)
            ? dump.Bytes.AsSpan(offset, length).ToArray()
            : dump.Bytes;
        if (await _host.SaveBytesAsync(bytes).ConfigureAwait(true) is { } path)
        {
            _hexInfo.Text = $"已导出 {bytes.Length} B · {Path.GetFileName(path)}";
        }
    }

    /// <summary>导出当前包的传输层载荷（Hex / Base64 / Raw / Text），复用主窗口的文件选择与载荷导出用例。</summary>
    private async Task ExportPayloadAsync(PayloadExportFormat format)
    {
        if (Current is not { } packet)
        {
            return;
        }

        if (await _host.ExportPacketPayloadAsync(packet.Id, format).ConfigureAwait(true) is { } path)
        {
            _hexInfo.Text = $"已导出载荷（{format.ToString().ToLowerInvariant()}）· {Path.GetFileName(path)}";
        }
    }

    /// <summary>是否有选区（虚拟化控件起点小于终点）。</summary>
    private bool HasHexSelection => _hex.HasSelection;

    private static SelectableTextBlock ValueText() => new()
    {
        Text = "—",
        FontSize = 11,
        Foreground = Ui.P.Text,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Right,
        HorizontalAlignment = HorizontalAlignment.Right,
    };

    private static void AddKv(Grid grid, int row, string label, Control value, int column = 0)
    {
        var key = Ui.Text(label, 11, Ui.P.Muted);
        Grid.SetRow(key, row);
        Grid.SetColumn(key, column);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, column + 1);
        grid.Children.Add(key);
        grid.Children.Add(value);
    }
}
