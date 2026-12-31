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
    private readonly StackPanel _treeTools;
    private readonly TextBlock _treeStats;
    private readonly WrapPanel _binvTools;
    private readonly HexTextView _hex;
    private readonly ScrollViewer _detailScroll;
    private readonly ScrollViewer _hexScroll;
    private readonly Grid _treeView;
    private readonly Grid _hexView;
    private readonly TextBlock _tabTreeLabel;
    private readonly TextBlock _tabHexLabel;
    private readonly Border _tabTreeChip;
    private readonly Border _tabHexChip;
    private readonly TextBlock _binvTabTreeLabel;
    private readonly TextBlock _binvTabHexLabel;
    private readonly Border _binvTabTreeChip;
    private readonly Border _binvTabHexChip;
    private readonly TextBlock _binvTitle;
    private readonly TextBlock _binvSub;
    private readonly TextBlock _hexInfo;
    private readonly TextBlock _hexStatus;
    private readonly TextBox _findInput;
    private readonly TextBlock _findCount;
    private readonly Grid _findBar;
    private readonly Border _findBand;
    private readonly Dictionary<HexFindMode, TextBlock> _findModeLabels = [];
    private readonly WrapPanel _legend;
    private readonly TextBlock _bandLabel;
    private readonly TextBlock _caseLabel;
    private readonly TextBlock _spacedLabel;
    private readonly TextBlock _offsetLabel;
    private readonly TextBlock _revealLabel;
    private readonly TextBlock _findToggleLabel;
    private readonly Dictionary<int, TextBlock> _rowLabels = [];
    private readonly ComboBox _sourceBox;
    private readonly ComboBox _encodingBox;
    private readonly List<ComboBoxItem> _sourceItems = [];
    private readonly Dictionary<TextBlock, Border> _chipBorders = [];
    private readonly Border _exportButton;
    private readonly TextBlock _footer;
    private readonly StackPanel _footerRow;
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
    private HexFindMode _findMode = HexFindMode.Auto;
    private string? _findError;
    private int _findIndex = -1;
    private int _bytesPerRow = HexDumpFormatter.DefaultBytesPerRow;
    private ByteTextEncoding _encoding = ByteTextEncoding.Auto;
    private ByteViewSource _source = ByteViewSource.RawFrame;
    /// <summary>按窗口分页的窗口起点（字节，相对当前来源）；换包 / 换来源时归零。</summary>
    private int _windowOffset;
    private Control _windowPrev = null!;
    private Control _windowNext = null!;
    private bool _bandOn = true;
    /// <summary>「明文显示」开关（§24.2 B5）：开启后允许选择解密明文来源（仍不伪造数据，不可用给原因）。</summary>
    private bool _reveal;
    private IReadOnlyList<ByteRegion> _regions = [];
    private int _offsetBase = 16;
    private bool _upperCase;
    private bool _spaced = true;
    private bool _findOpen;
    private bool _hexMode;
    private bool _treeHasNodes;
    private bool _syncingUi;
    private bool _pendingPacketNote;
    private int _shownByteLength;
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

        // ── 协议树视图（头部卡片：图标 + 包号 + 标签 + 复制；键值卡；胶囊页签 + 协议树面板）──────────────
        _title = Ui.Text("包详情", 14.5, palette.Text, FontWeight.SemiBold);
        _tags = new WrapPanel { Orientation = Orientation.Horizontal };
        _time = ValueText();
        _flow = ValueText();
        _length = ValueText();
        _direction = ValueText();
        _verdict = ValueText();
        _experts = ValueText();
        // 时间 / 流 / 长度是结构化数值（等宽更易读），方向 / 结论 / 专家按语义着色（见 ShowPacket）
        _time.FontFamily = Ui.MonoFont;
        _flow.FontFamily = Ui.MonoFont;
        _length.FontFamily = Ui.MonoFont;
        _time.FontSize = 10.5;
        _flow.FontSize = 10.5;
        _length.FontSize = 10.5;

        // 键值两两并排（3 行 × 2 组）+ 列间 1px 分隔线：左组 时间 / 长度 / 结论，右组 流 / 方向 / 专家
        var kv = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,1,Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            RowSpacing = 5,
            ColumnSpacing = 8,
        };
        var kvCells = new (string Label, Control Value)[]
        {
            ("时间", _time), ("流", _flow), ("长度", _length),
            ("方向", _direction), ("结论", _verdict), ("专家", _experts),
        };
        for (var i = 0; i < kvCells.Length; i++)
        {
            // 奇数列（空列 2）留给竖分隔线：左组 0/1 列，右组 3/4 列
            AddKv(kv, i / 2, kvCells[i].Label, kvCells[i].Value, (i % 2) * 3);
        }

        var kvDivider = new Border
        {
            Background = palette.Divider,
            Width = 1,
            Margin = new Thickness(4, 0, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(kvDivider, 2);
        Grid.SetRowSpan(kvDivider, 3);
        kv.Children.Add(kvDivider);
        var kvCard = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 9, 12, 9),
            Child = kv,
        };

        _detail = new SelectableTextBlock
        {
            Text = string.Empty,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(10, 8, 10, 10),
        };
        // 树与纯文本共用同一个滚动区：有结构化详情时显示可折叠树，否则回落到文本
        var detailBody = new StackPanel { Spacing = 2, Margin = new Thickness(6, 6, 6, 8) };
        detailBody.Children.Add(_tree);
        detailBody.Children.Add(_detail);
        _detailScroll = new ScrollViewer
        {
            Content = detailBody,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // 页签（协议树 / 字节）：胶囊页签，激活态 AccentSoft 底 + AccentText 字；树视图与字节视图各放一组
        _tabTreeLabel = Ui.Text("协议树", 10.5, palette.Muted);
        _tabHexLabel = Ui.Text("字节", 10.5, palette.Muted);
        _tabTreeChip = TabChip(_tabTreeLabel, () => SetHexMode(false));
        _tabHexChip = TabChip(_tabHexLabel, () => SetHexMode(true));
        _binvTabTreeLabel = Ui.Text("协议树", 10, palette.Muted);
        _binvTabHexLabel = Ui.Text("字节", 10, palette.Muted);
        _binvTabTreeChip = TabChip(_binvTabTreeLabel, () => SetHexMode(false));
        _binvTabHexChip = TabChip(_binvTabHexLabel, () => SetHexMode(true));

        // 协议树模式下的操作条（统计 + 全展开 / 全折叠），仅树视图可见
        _treeStats = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true);
        _treeStats.VerticalAlignment = VerticalAlignment.Center;
        _treeStats.Margin = new Thickness(0, 0, 4, 0);
        _treeTools = Ui.HStack(4);
        _treeTools.IsVisible = false;
        _treeTools.HorizontalAlignment = HorizontalAlignment.Right;
        _treeTools.VerticalAlignment = VerticalAlignment.Center;
        _treeTools.Children.Add(_treeStats);
        _treeTools.Children.Add(TreeToolButton("全展开", "expand", () => _tree.ExpandAll()));
        _treeTools.Children.Add(TreeToolButton("全折叠", "collapse", () => _tree.CollapseAll()));

        // 树面板头部带：浅底 + 底部分隔线，左侧页签、右侧统计与操作
        var treeTabs = Ui.HStack(2);
        treeTabs.VerticalAlignment = VerticalAlignment.Center;
        treeTabs.Children.Add(_tabTreeChip);
        treeTabs.Children.Add(_tabHexChip);
        var treeHeadRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        treeHeadRow.Children.Add(treeTabs);
        Grid.SetColumn(_treeTools, 2);
        treeHeadRow.Children.Add(_treeTools);
        var treeHeadBand = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(8, 6, 8, 6),
            Child = treeHeadRow,
        };

        // 树面板：白底卡片 + 1px 描边 + 8px 圆角，头部带吸顶在滚动区之上
        var treePanel = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                Children = { treeHeadBand, _detailScroll },
            },
        };
        Grid.SetRow(_detailScroll, 1);

        // 头部卡片：左侧 30px 主色浅底图标 + 包号标题 + 标签，右侧描边胶囊「复制详情」
        var copyLabel = Ui.HStack(4);
        copyLabel.VerticalAlignment = VerticalAlignment.Center;
        copyLabel.Children.Add(Ui.Icon("copy", 11, palette.Muted));
        copyLabel.Children.Add(Ui.Text("复制详情", 10.5, palette.Muted));
        var copyTree = Ui.Clickable(
            copyLabel,
            () => _ = _host.RunSafeAsync(CopyAsync),
            bg: palette.Surface,
            hover: palette.Selected,
            border: palette.Border,
            radius: 999,
            padding: new Thickness(9, 4, 10, 4));
        copyTree.VerticalAlignment = VerticalAlignment.Top;
        var pktIcon = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = palette.AccentSoft,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new Viewbox { Width = 16, Height = 16, Child = Ui.Icon("pulse", 16, palette.AccentText) },
        };
        var headText = new StackPanel { Spacing = 5 };
        headText.Children.Add(_title);
        headText.Children.Add(_tags);
        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        titleRow.Children.Add(pktIcon);
        Grid.SetColumn(headText, 1);
        titleRow.Children.Add(headText);
        Grid.SetColumn(copyTree, 2);
        titleRow.Children.Add(copyTree);

        _treeView = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = 10,
            Children = { titleRow, kvCard, treePanel },
        };
        Grid.SetRow(kvCard, 1);
        Grid.SetRow(treePanel, 2);
        // 窄坞（嵌入面板 / 小窗）下树头部带放不下统计文字时自动隐藏，保证页签与两个按钮不被挤出右缘
        _treeView.SizeChanged += (_, _) => _treeStats.IsVisible = _treeView.Bounds.Width >= 430;

        // ── 二进制与文本视图（原型 .binv：头部两行标题 + 工具栏 + 查找条 + 表 + 底栏）────────────────────
        _binvTitle = Ui.Text("包 #—", 12.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        _binvSub = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        var binvIcon = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(6),
            Background = palette.AccentSoft,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Viewbox
            {
                Width = 15,
                Height = 15,
                Child = Ui.Icon("cube", 15, palette.AccentText),
            },
        };
        var binvTitles = new StackPanel { Spacing = 1 };
        binvTitles.Children.Add(_binvTitle);
        binvTitles.Children.Add(_binvSub);
        var binvTabs = Ui.HStack(2);
        binvTabs.VerticalAlignment = VerticalAlignment.Center;
        binvTabs.Children.Add(_binvTabTreeChip);
        binvTabs.Children.Add(_binvTabHexChip);
        var binvHead = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        binvHead.Children.Add(binvIcon);
        Grid.SetColumn(binvTitles, 1);
        binvHead.Children.Add(binvTitles);
        Grid.SetColumn(binvTabs, 2);
        binvHead.Children.Add(binvTabs);
        // 原型 .binv-head：padding 10 12 8 14 + 底部分隔线
        var binvHeadBand = new Border
        {
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10, 12, 8),
            Child = binvHead,
        };

        // 工具栏：来源 / 每行 8·16·32 / Hex 大小写 / 偏移进制 / 编码 / 分区色带 / 明文显示 / 查找 / 复制 Hex / 复制文本 / 保存 .bin
        _binvTools = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _sourceBox = new ComboBox
        {
            Height = 24,
            MinHeight = 0,
            FontSize = 10.5,
            Padding = new Thickness(6, 0, 4, 0),
            CornerRadius = new CornerRadius(4),
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            MinWidth = 118,
            MaxDropDownHeight = 280,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var source in new[]
                 {
                     ByteViewSource.RawFrame, ByteViewSource.TransportPayload, ByteViewSource.ReassembledStream,
                     ByteViewSource.DecryptedAppLayer, ByteViewSource.ModifiedPreview,
                 })
        {
            var item = new ComboBoxItem { Content = SourceLabel(source), FontSize = 10.5 };
            _sourceItems.Add(item);
            _sourceBox.Items.Add(item);
        }

        _sourceBox.SelectionChanged += (_, _) =>
        {
            if (_syncingUi || _sourceBox.SelectedIndex < 0)
            {
                return;
            }

            var picked = SourceAt(_sourceBox.SelectedIndex);
            if (picked != _source)
            {
                SetSource(picked);
            }
        };
        _binvTools.Children.Add(LabeledControl("来源", _sourceBox));

        var rowSeg = Ui.HStack(0);
        rowSeg.VerticalAlignment = VerticalAlignment.Center;
        foreach (var size in (int[])[8, 16, 32])
        {
            var label = Ui.Text(size.ToString(), 11, palette.Muted, mono: true);
            _rowLabels[size] = label;
            rowSeg.Children.Add(SegmentButton(label, () => SetBytesPerRow(size)));
        }

        _binvTools.Children.Add(LabeledControl("每行", SegmentGroup(rowSeg)));

        _caseLabel = Ui.Text("Hex 小写", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_caseLabel, ToggleCase));

        _spacedLabel = Ui.Text("格式化 · 2 位+空格", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_spacedLabel, ToggleSpaced));

        _offsetLabel = Ui.Text("偏移：十六进制", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_offsetLabel, () => SetOffsetBase(_offsetBase == 16 ? 10 : 16)));

        _encodingBox = new ComboBox
        {
            Height = 24,
            MinHeight = 0,
            FontSize = 10.5,
            Padding = new Thickness(6, 0, 4, 0),
            CornerRadius = new CornerRadius(4),
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            MinWidth = 118,
            MaxDropDownHeight = 240,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var label in new[] { "Auto（UTF-8 失败→Latin-1）", "UTF-8", "ASCII", "Latin-1" })
        {
            _encodingBox.Items.Add(new ComboBoxItem { Content = label, FontSize = 10.5 });
        }

        _encodingBox.SelectionChanged += (_, _) =>
        {
            if (_syncingUi || _encodingBox.SelectedIndex < 0)
            {
                return;
            }

            var picked = EncodingAt(_encodingBox.SelectedIndex);
            if (picked != _encoding)
            {
                SetEncoding(picked);
            }
        };
        _binvTools.Children.Add(LabeledControl("编码", _encodingBox));

        _bandLabel = Ui.Text("分区色带", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_bandLabel, ToggleBand));

        _revealLabel = Ui.Text("明文显示", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_revealLabel, ToggleReveal));

        _findToggleLabel = Ui.Text("查找", 11, palette.Muted);
        _binvTools.Children.Add(ToolbarToggle(_findToggleLabel, ToggleFind));

        // §24.2（10）按窗口分页：大包只渲染一个窗口，翻页按钮按当前窗口边界显隐
        _windowPrev = Ui.Clickable(
            Ui.Text("◀ 上窗", 9.5, palette.Muted, mono: true),
            () => _ = _host.RunSafeAsync(() => ShiftWindowAsync(-1)),
            radius: 6,
            padding: new Thickness(6, 2, 6, 2));
        _windowNext = Ui.Clickable(
            Ui.Text("下窗 ▶", 9.5, palette.Muted, mono: true),
            () => _ = _host.RunSafeAsync(() => ShiftWindowAsync(1)),
            radius: 6,
            padding: new Thickness(6, 2, 6, 2));
        _windowPrev.IsVisible = false;
        _windowNext.IsVisible = false;
        _binvTools.Children.Add(_windowPrev);
        _binvTools.Children.Add(_windowNext);

        var copyHexButton = ToolbarButton(ActionLabel("复制 Hex", "cube"), () => _ = _host.RunSafeAsync(CopyHexAsync));
        var copyTextButton = ToolbarButton(Ui.Text("复制文本", 10.5, palette.Text), () => _ = _host.RunSafeAsync(CopyTextAsync));
        _exportButton = ToolbarButton(ActionLabel("保存 .bin", "share"), () => _ = _host.RunSafeAsync(ExportBytesAsync));
        _binvTools.Children.Add(copyHexButton);
        _binvTools.Children.Add(copyTextButton);
        _binvTools.Children.Add(_exportButton);

        // 查找条：输入 + 模式（自动 / Hex / 文本）+ 计数 + ↑ ↓ ×
        _findInput = Ui.Input(watermark: "查找 Hex（45 00 7f）或文本…", mono: true, height: 24);
        _findInput.TextChanged += (_, _) => RunFind(reset: true);
        _findCount = Ui.Text(string.Empty, 10, palette.Muted, mono: true);
        _findCount.VerticalAlignment = VerticalAlignment.Center;
        _findCount.MinWidth = 48;
        _findCount.Margin = new Thickness(2, 0, 2, 0);
        var modeStack = Ui.HStack(0);
        modeStack.VerticalAlignment = VerticalAlignment.Center;
        foreach (var (mode, label) in (ValueTuple<HexFindMode, string>[])
                 [(HexFindMode.Auto, "自动"), (HexFindMode.Hex, "Hex"), (HexFindMode.Text, "文本")])
        {
            var modeLabel = Ui.Text(label, 10.5, palette.Muted);
            _findModeLabels[mode] = modeLabel;
            modeStack.Children.Add(SegmentButton(modeLabel, () => SetFindMode(mode)));
        }

        var findPrev = ToolbarButton(Ui.Text("↑", 11, palette.Text), () => StepFind(-1));
        var findNext = ToolbarButton(Ui.Text("↓", 11, palette.Text), () => StepFind(1));
        var findClose = ToolbarButton(Ui.Text("×", 11, palette.Text), () => CloseFind());
        foreach (var button in new[] { findPrev, findNext, findClose })
        {
            button.Padding = new Thickness(6, 0, 6, 0);
            button.MinWidth = 26;
            button.Margin = default;
        }

        _findBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 6,
            IsVisible = true,
        };
        _findBar.Children.Add(_findInput);
        var modeGroup = SegmentGroup(modeStack);
        Grid.SetColumn(modeGroup, 1);
        _findBar.Children.Add(modeGroup);
        Grid.SetColumn(_findCount, 2);
        _findBar.Children.Add(_findCount);
        Grid.SetColumn(findPrev, 3);
        _findBar.Children.Add(findPrev);
        Grid.SetColumn(findNext, 4);
        _findBar.Children.Add(findNext);
        Grid.SetColumn(findClose, 5);
        _findBar.Children.Add(findClose);
        _findCount.HorizontalAlignment = HorizontalAlignment.Right;
        _findCount.TextAlignment = TextAlignment.Right;
        // 原型 .binv-find：padding 6 12 + 底部分隔线，独立一条带
        _findBand = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 12, 6),
            IsVisible = false,
            Child = _findBar,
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

        _hexStatus = Ui.Text(string.Empty, 10, palette.Muted, mono: true, ellipsis: true);
        _hexStatus.VerticalAlignment = VerticalAlignment.Center;
        _hexStatus.IsVisible = false;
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
        // 字节区宽度变化时缩放字号适配宽度，避免横向溢出堆叠
        _hexScroll.SizeChanged += (_, _) => AutoFitHex();
        ScrollViewer.SetIsScrollChainingEnabled(_hexScroll, true);
        ScrollViewer.SetIsScrollChainingEnabled(_detailScroll, true);

        // §24.2（11）选区备注：单行编辑条（Enter 保存 / Esc 取消）+ chips（点即选中对应字节）
        _noteScope = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true);
        _noteInput = Ui.Input(watermark: "输入备注（绑定该字节选区，Hex/文本共用锚点）", height: 22);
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

        // 底栏：备注 chips/编辑条 → 选区信息 + 添加选区备注 + 来源说明 → 彩色图例（原型 .binv-foot）
        var addNoteLabel = Ui.HStack(4);
        addNoteLabel.VerticalAlignment = VerticalAlignment.Center;
        addNoteLabel.Children.Add(Ui.Icon("plus", 12, palette.Text));
        addNoteLabel.Children.Add(Ui.Text("添加选区备注", 10.5, palette.Text));
        var addNoteButton = Ui.Clickable(
            addNoteLabel,
            OpenNoteEditor,
            bg: palette.Surface,
            hover: palette.Selected,
            border: palette.Border,
            radius: 5,
            padding: new Thickness(8, 0, 8, 0));
        addNoteButton.Height = 24;
        addNoteButton.VerticalAlignment = VerticalAlignment.Center;

        _hexInfo = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        _hexInfo.VerticalAlignment = VerticalAlignment.Center;
        _hexInfo.MaxWidth = 360;
        _hexInfo.HorizontalAlignment = HorizontalAlignment.Right;
        _hexStatus.VerticalAlignment = VerticalAlignment.Center;
        var selRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = 10,
        };
        selRow.Children.Add(_hexStatus);
        Grid.SetColumn(addNoteButton, 1);
        selRow.Children.Add(addNoteButton);
        Grid.SetColumn(_hexInfo, 2);
        selRow.Children.Add(_hexInfo);

        // 图例用 WrapPanel：详情坞宽度放不下时会自动换行，避免末段（应用）被裁掉
        _legend = new WrapPanel { Orientation = Orientation.Horizontal };
        _legend.Margin = new Thickness(0, 0, 0, 0);
        _legend.IsVisible = false;

        var footStack = new StackPanel { Spacing = 6 };
        footStack.Children.Add(_noteArea);
        footStack.Children.Add(selRow);
        footStack.Children.Add(_legend);
        var hexFoot = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 10),
            ClipToBounds = true,
            Child = footStack,
        };

        // 原型 .binv-tools：浅底工具带 + 底部分隔线，8px 上下内边距、12px 左右内边距
        var toolsBand = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 12, 8),
            Child = _binvTools,
        };

        _hexView = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            IsVisible = false,
            Children = { binvHeadBand, toolsBand, _findBand, _hexScroll, hexFoot },
        };
        Grid.SetRow(toolsBand, 1);
        Grid.SetRow(_findBand, 2);
        Grid.SetRow(_hexScroll, 3);
        Grid.SetRow(hexFoot, 4);

        _content = new Grid { IsVisible = false, Children = { _treeView, _hexView } };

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

        _footer = Ui.Text("详情 · 网卡通道", 10.5, palette.Muted);
        _footerRow = Ui.HStack(5);
        _footerRow.Children.Add(Ui.Icon("cube", 11, palette.Muted));
        _footerRow.Children.Add(_footer);
        _treeView.Margin = new Thickness(12);

        Root = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(0),
            ClipToBounds = true,
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                Children = { body, _footerRow },
            },
        };
        Grid.SetRow(_footerRow, 1);
        _footerRow.Margin = new Thickness(12, 8, 12, 10);

        // 局部手势（§24.2（13））：同手势三个页面各登记一次，由可见的那个详情坞响应
        _host.AddShortcut(Key.F, KeyModifiers.Control, "Ctrl+F", "详情·查找字节", OpenFind);
        _host.AddShortcut(Key.F3, KeyModifiers.None, "F3", "详情·下一处命中", FindNext);
        _host.AddShortcut(Key.Escape, KeyModifiers.None, "Esc", "详情·关闭浮动条", CloseTransient);

        StyleRowChips();
        UpdateSourceChoices();
        _syncingUi = true;
        _sourceBox.SelectedIndex = 0;
        _encodingBox.SelectedIndex = 0;
        _syncingUi = false;
        ApplyMode();
    }

    /// <summary>带前置灰色标签的工具栏控件（如「来源 [下拉]」）。</summary>
    private static StackPanel LabeledControl(string label, Control control)
    {
        var stack = Ui.HStack(5);
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Margin = new Thickness(0, 2, 8, 2);
        var caption = Ui.Text(label, 10.5, Ui.P.Muted);
        caption.VerticalAlignment = VerticalAlignment.Center;
        stack.Children.Add(caption);
        stack.Children.Add(control);
        return stack;
    }

    /// <summary>
    /// 可点击芯片底板（原型 .bin-tgl / .seg-btn）：自己管理边框与底色，
    /// 避免 <see cref="Ui.Clickable"/> 悬停结束把动态选中态重置回创建时底色。
    /// </summary>
    private static Border InteractiveChip(TextBlock label, Action onClick, Thickness padding, double height, bool bordered, double radius, double minWidth = 0)
    {
        label.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border
        {
            Child = label,
            Padding = padding,
            Height = height,
            MinWidth = minWidth,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(radius),
            BorderThickness = bordered ? new Thickness(1) : default,
            BorderBrush = bordered ? Ui.P.Border : null,
            Background = bordered ? Ui.P.Surface : Ui.P.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        border.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
            {
                return;
            }

            onClick();
            e.Handled = true;
        };
        return border;
    }

    /// <summary>
    /// 胶囊页签（协议树 / 字节）：激活态由 <see cref="StyleTab"/> 刷成 AccentSoft 底 + AccentText 字并记在底板的 <c>Tag</c>（激活标记）里；
    /// 悬停只对非激活页签叠中性底色，避免把激活底色冲掉（与 <see cref="InteractiveChip"/> 同一思路）。
    /// </summary>
    /// <param name="label">页签文字。</param>
    /// <param name="onClick">点击切换动作。</param>
    private static Border TabChip(TextBlock label, Action onClick)
    {
        label.VerticalAlignment = VerticalAlignment.Center;
        var chip = new Border
        {
            Child = label,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4),
            Background = Ui.P.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = false,
        };
        chip.PointerEntered += (_, _) =>
        {
            if (chip.Tag is false)
            {
                chip.Background = Ui.P.Hover;
            }
        };
        chip.PointerExited += (_, _) =>
        {
            if (chip.Tag is false)
            {
                chip.Background = Ui.P.Transparent;
            }
        };
        chip.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
            {
                return;
            }

            onClick();
            e.Handled = true;
        };
        return chip;
    }

    /// <summary>协议树工具按钮（矢量图标 + 文案的描边小胶囊：全展开 / 全折叠）。</summary>
    /// <param name="text">按钮文案。</param>
    /// <param name="icon">图标名（<see cref="Ui.Icon"/> 表）。</param>
    /// <param name="onClick">点击动作。</param>
    private static Border TreeToolButton(string text, string icon, Action onClick)
    {
        var row = Ui.HStack(4);
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(Ui.Icon(icon, 11, Ui.P.Muted));
        row.Children.Add(Ui.Text(text, 9.5, Ui.P.Muted));
        var button = Ui.Clickable(row, onClick, bg: Ui.P.Surface, hover: Ui.P.Selected, border: Ui.P.Border, radius: 5, padding: new Thickness(6, 2, 7, 2));
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    /// <summary>工具栏切换按钮（原型 .bin-tgl）：内部文本与底色由 <see cref="StyleToggle"/> 按状态刷新。</summary>
    private Border ToolbarToggle(TextBlock label, Action onClick)
    {
        var button = InteractiveChip(label, onClick, new Thickness(8, 0, 8, 0), 24, bordered: true, radius: 5);
        button.Margin = new Thickness(0, 2, 4, 2);
        _chipBorders[label] = button;
        button.PointerEntered += (_, _) => button.Background = Ui.P.Selected;
        button.PointerExited += (_, _) => StyleRowChips();
        return button;
    }

    /// <summary>分段按钮（原型 .seg-mini .seg-btn）：由外层 <see cref="SegmentGroup"/> 统一描边。</summary>
    private Border SegmentButton(TextBlock label, Action onClick)
    {
        var segment = InteractiveChip(label, onClick, new Thickness(6, 0, 6, 0), 22, bordered: false, radius: 0, minWidth: 26);
        _chipBorders[label] = segment;
        return segment;
    }

    /// <summary>分段控件外框（原型 .seg-mini：单层 1px 描边 + 圆角裁剪）。</summary>
    private static Border SegmentGroup(Control content) => new()
    {
        Background = Ui.P.Surface,
        BorderBrush = Ui.P.Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        ClipToBounds = true,
        VerticalAlignment = VerticalAlignment.Center,
        Child = content,
    };

    /// <summary>工具栏动作按钮（复制 Hex / 复制文本 / 保存 .bin，以及查找条方向按钮）。</summary>
    private static Border ToolbarButton(Control content, Action onClick)
    {
        var button = Ui.Clickable(content, onClick, bg: Ui.P.Surface, hover: Ui.P.Selected, border: Ui.P.Border, radius: 4, padding: new Thickness(8, 0, 8, 0));
        button.Height = 24;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(0, 2, 4, 2);
        return button;
    }

    /// <summary>带图标的小号动作文案（图标 12 + 10.5 号文字）。</summary>
    private static StackPanel ActionLabel(string text, string icon)
    {
        var row = Ui.HStack(4);
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(Ui.Icon(icon, 12, Ui.P.Text));
        row.Children.Add(Ui.Text(text, 10.5, Ui.P.Text));
        return row;
    }

    /// <summary>工具栏来源下拉第 <paramref name="index"/> 项对应的来源。</summary>
    private static ByteViewSource SourceAt(int index) => index switch
    {
        1 => ByteViewSource.TransportPayload,
        2 => ByteViewSource.ReassembledStream,
        3 => ByteViewSource.DecryptedAppLayer,
        4 => ByteViewSource.ModifiedPreview,
        _ => ByteViewSource.RawFrame,
    };

    /// <summary>工具栏编码下拉第 <paramref name="index"/> 项对应的编码（按原型顺序 Auto / UTF-8 / ASCII / Latin-1）。</summary>
    private static ByteTextEncoding EncodingAt(int index) => index switch
    {
        1 => ByteTextEncoding.Utf8,
        2 => ByteTextEncoding.Ascii,
        3 => ByteTextEncoding.Latin1,
        _ => ByteTextEncoding.Auto,
    };

    /// <summary>编码 → 下拉索引。</summary>
    private static int EncodingIndex(ByteTextEncoding encoding) => encoding switch
    {
        ByteTextEncoding.Utf8 => 1,
        ByteTextEncoding.Ascii => 2,
        ByteTextEncoding.Latin1 => 3,
        _ => 0,
    };

    /// <summary>来源 → 下拉索引。</summary>
    private static int SourceIndex(ByteViewSource source) => source switch
    {
        ByteViewSource.TransportPayload => 1,
        ByteViewSource.ReassembledStream => 2,
        ByteViewSource.DecryptedAppLayer => 3,
        ByteViewSource.ModifiedPreview => 4,
        _ => 0,
    };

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
        _pendingPacketNote = false;
        _shownByteLength = 0;
        _treeHasNodes = false;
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
        _pendingPacketNote = false;
        _treeHasNodes = false;
        _shownByteLength = packet.CapturedLength;
        _hex.Clear();
        _hexInfo.Text = string.Empty;
        _hexStatus.Text = string.Empty;
        ResetFind();
        ResetNotes();
        var palette = Ui.P;
        _empty.IsVisible = false;
        _content.IsVisible = true;
        _title.Text = $"包 #{packet.Sequence}";

        // 标签：协议 / 处理结论 / 方向三枚胶囊，间距用外边距（WrapPanel 自身无间距属性），换行时上下也留白
        var label = TrafficAnalysis.ProtoLabel(packet);
        var verdictKey = TrafficAnalysis.VerdictKey(packet.Verdict);
        _tags.Children.Clear();
        foreach (var tag in (Border[])
                 [
                     Ui.ProtoTag(label, TrafficAnalysis.ProtoKeyOf(label)),
                     Ui.ProtoTag(TrafficAnalysis.VerdictLabel(packet.Verdict), TrafficAnalysis.VerdictTagKey(verdictKey)),
                     Ui.Tag(packet.Direction switch
                     {
                         PacketDirection.Outbound => "发送",
                         PacketDirection.Inbound => "接收",
                         _ => "方向未知",
                     }, palette.TagSlateBg, palette.TagSlateFg, 9.5, 17, 3),
                 ])
        {
            tag.Margin = new Thickness(0, 0, 6, 0);
            _tags.Children.Add(tag);
        }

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
        // 结论按语义着色（放行绿 / 改包琥珀 / 拦截·丢弃红），专家条数非零时高亮提示
        _verdict.Foreground = packet.Verdict switch
        {
            PacketVerdict.Pass => palette.OkFg,
            PacketVerdict.Modified => palette.InfFg,
            PacketVerdict.Blocked or PacketVerdict.Dropped => palette.BadFg,
            _ => palette.Text,
        };
        _verdict.FontWeight = packet.Verdict == PacketVerdict.None ? FontWeight.Normal : FontWeight.SemiBold;
        _experts.Text = packet.ExpertCount == 0 ? "无" : $"{packet.ExpertCount} 条";
        _experts.Foreground = packet.ExpertCount == 0 ? palette.Muted : palette.InfFg;
        _experts.FontWeight = packet.ExpertCount == 0 ? FontWeight.Normal : FontWeight.SemiBold;
        _treeStats.Text = string.Empty;
        ShowFallback("正在读取协议树…");
        UpdateBinvHeader();
        ApplyMode();
        _ = _host.RunSafeAsync(() => LoadNotesAsync(packet));
        if (_hexMode)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet, applyFocus: true));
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
        _treeHasNodes = true;
        var counts = ProtocolTreeView.Count(detail.Root);
        _treeStats.Text = counts.Experts > 0
            ? $"{counts.Nodes} 个协议 · {counts.Fields} 个字段 · {counts.Experts} 条专家"
            : $"{counts.Nodes} 个协议 · {counts.Fields} 个字段";
        _treeTools.IsVisible = !_hexMode;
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
        _treeHasNodes = false;
        _treeStats.Text = string.Empty;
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
        _hexInfo.Text = string.Empty;
        ApplyMode();
        UpdateHexStatus();
        UpdateLegend();
        UpdateNotes();
        if (hex && Current is { } packet && _hexLoadedId != packet.Id)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet, applyFocus: true));
        }
    }

    /// <summary>按当前模式切换「协议树视图 / 二进制与文本视图」并同步页签风格与头部信息。</summary>
    private void ApplyMode()
    {
        _treeView.IsVisible = !_hexMode;
        _hexView.IsVisible = _hexMode;
        _detailScroll.IsVisible = !_hexMode;
        _hexScroll.IsVisible = _hexMode;
        _treeTools.IsVisible = !_hexMode && _treeHasNodes;
        _footerRow.IsVisible = !_hexMode;
        StyleTab(_tabTreeLabel, _tabTreeChip, !_hexMode);
        StyleTab(_tabHexLabel, _tabHexChip, _hexMode);
        StyleTab(_binvTabTreeLabel, _binvTabTreeChip, false);
        StyleTab(_binvTabHexLabel, _binvTabHexChip, true);
        ApplyFindVisibility();
        UpdateBinvHeader();
    }

    /// <summary>刷新页签激活态：激活页签 AccentSoft 底 + AccentText 半粗字，未激活透明底 + Muted；底板 <c>Tag</c> 记录激活标记供悬停处理判断。</summary>
    /// <param name="label">页签文字。</param>
    /// <param name="chip">页签底板（<see cref="TabChip"/> 创建）。</param>
    /// <param name="active">是否当前页签。</param>
    private static void StyleTab(TextBlock label, Border chip, bool active)
    {
        var palette = Ui.P;
        label.Foreground = active ? palette.AccentText : palette.Muted;
        label.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        chip.Background = active ? palette.AccentSoft : palette.Transparent;
        chip.Tag = active;
    }

    /// <summary>刷新二进制查看器头部两行标题（原型 .binv-head：包号 · 协议 · 长度 / 应用 · 源 → 目的 · 来源 · 总长）。</summary>
    private void UpdateBinvHeader()
    {
        if (Current is not { } packet)
        {
            _binvTitle.Text = "包 #—";
            _binvSub.Text = string.Empty;
            return;
        }

        var length = _shownByteLength > 0 ? _shownByteLength : packet.CapturedLength;
        _binvTitle.Text = $"包 #{packet.Sequence} · {TrafficAnalysis.ProtoLabel(packet)} · {length} B";
        var app = string.IsNullOrWhiteSpace(packet.ProcessName) ? "未知应用" : packet.ProcessName;
        var src = Endpoint(packet.SrcIp, packet.SrcPort);
        var dst = Endpoint(packet.DstIp, packet.DstPort);
        var endpoints = src.Length > 0 && dst.Length > 0 ? $"{src} → {dst}" : packet.Flow ?? "—";
        _binvSub.Text = $"{app} · {endpoints} · 来源：{SourceLabel(_source)} · 总长 {length} B";
    }

    private static string Endpoint(string? ip, int? port) =>
        string.IsNullOrWhiteSpace(ip) ? string.Empty : port is { } value ? $"{ip}:{value}" : ip;

    /// <summary>按「明文显示」开关刷新来源下拉可用性（不可用项置灰并带原因，原型 B4）。</summary>
    private void UpdateSourceChoices()
    {
        for (var i = 0; i < _sourceItems.Count; i++)
        {
            var (enabled, reason) = SourceAt(i) switch
            {
                ByteViewSource.RawFrame or ByteViewSource.TransportPayload or ByteViewSource.ReassembledStream => (true, (string?)null),
                ByteViewSource.DecryptedAppLayer => _reveal ? (true, null) : (false, "需开启明文显示"),
                _ => (false, "仅改包预览可用"),
            };
            _sourceItems[i].IsEnabled = enabled;
            _sourceItems[i].Content = enabled ? SourceLabel(SourceAt(i)) : $"{SourceLabel(SourceAt(i))}（{reason}）";
        }
    }

    /// <summary>把下拉选中项同步成当前状态（不触发 SelectionChanged 回声）。</summary>
    private void SyncDropdowns()
    {
        _syncingUi = true;
        var sourceIndex = SourceIndex(_source);
        if (_sourceBox.SelectedIndex != sourceIndex && sourceIndex < _sourceItems.Count && _sourceItems[sourceIndex].IsEnabled)
        {
            _sourceBox.SelectedIndex = sourceIndex;
        }

        var encodingIndex = EncodingIndex(_encoding);
        if (_encodingBox.SelectedIndex != encodingIndex)
        {
            _encodingBox.SelectedIndex = encodingIndex;
        }

        _syncingUi = false;
    }

    /// <param name="packet">当前包。</param>
    /// <param name="applyFocus">是否应用来源给出的聚焦偏移（换包 / 换来源 / 首次进字节页时为真；手动翻窗与备注跳转时为假，避免把用户拉回聚焦窗）。</param>
    private async Task LoadHexAsync(PacketRowDto packet, bool applyFocus = false)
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
            _hexStatus.IsVisible = _hexMode;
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
            _shownByteLength = dto.TotalBytes > 0 ? dto.TotalBytes : packet.CapturedLength;
            _hex.SetMessage($"（{SourceLabel(_source)} 不可用）\n{dto.SourceNote ?? "该来源暂不可用。"}");
            _hexInfo.Text = "不可用";
            _windowPrev.IsVisible = false;
            _windowNext.IsVisible = false;
            _hexStatus.IsVisible = true;
            _hexStatus.Text = dto.SourceNote ?? string.Empty;
            ResetFind();
            UpdateLegend();
            UpdateBinvHeader();
            return;
        }

        _dump = HexDumpFormatter.Build(dto.Hex, _bytesPerRow, _encoding, _upperCase, _offsetBase, _spaced);
        ApplyHexText();
        UpdateLegend();
        _windowOffset = dto.Offset;
        _windowPrev.IsVisible = dto.Offset > 0;
        _windowNext.IsVisible = dto.Truncated;
        _shownByteLength = dto.TotalBytes > 0 ? dto.TotalBytes : packet.CapturedLength;
        UpdateBinvHeader();
        var windowBytes = dto.Hex.Length == 0 ? 0 : (dto.Hex.Length + 1) / 3;
        var total = dto.TotalBytes <= windowBytes
            ? $"共 {dto.TotalBytes} B"
            : $"窗口 0x{dto.Offset:X4}–0x{dto.Offset + windowBytes - 1:X4} · 共 {dto.TotalBytes} B";
        _hexInfo.Text = dto.SourceNote is { Length: > 0 } note ? $"{note} · {total}" : total;
        RunFind(reset: false);
        UpdateHexStatus();
        AutoFitHex();
        if (applyFocus && dto.FocusOffset is { } focus && focus >= 0)
        {
            // 来源给出聚焦偏移（如重组流中本包贡献起点）：不在当前窗口时翻到包含它的那一窗，否则滚到其所在行。
            var loadedBytes = dto.Hex.Length == 0 ? 0 : (dto.Hex.Length + 1) / 3;
            var relative = focus - _windowOffset;
            if (relative < 0 || relative >= loadedBytes)
            {
                var target = WindowStartFor(focus);
                if (target != _windowOffset)
                {
                    // 递归时仍带 applyFocus：新窗口读回后 relative 落入窗口内，由下一层负责滚动到本包所在行。
                    _windowOffset = target;
                    await LoadHexAsync(packet, applyFocus: true).ConfigureAwait(true);
                    return;
                }
            }
            else
            {
                // 新转储写入后 ScrollViewer 的 Extent 要到下一轮布局才更新，立即设偏移会被钳到旧范围。
                Avalonia.Threading.Dispatcher.UIThread.Post(
                    () => ScrollToRow(relative / _bytesPerRow),
                    Avalonia.Threading.DispatcherPriority.Background);
            }
        }

        CompletePendingPacketNote();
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
        _shownByteLength = Current?.CapturedLength ?? 0;
        SyncDropdowns();
        _dump = null;
        _regions = [];
        _hex.ClearSelection();
        ResetFind();
        ResetNotes();
        UpdateLegend();
        UpdateBinvHeader();
        if (Current is { } packet)
        {
            _ = _host.RunSafeAsync(() => LoadNotesAsync(packet));
            if (_hexMode)
            {
                _ = _host.RunSafeAsync(() => LoadHexAsync(packet, applyFocus: true));
            }
        }
    }

    /// <summary>来源显示名（原型 buildSources：原始帧 / 传输载荷 / 重组流 / 解密后明文 / 改包预览）。</summary>
    private static string SourceLabel(ByteViewSource source) => source switch
    {
        ByteViewSource.RawFrame => "原始帧",
        ByteViewSource.TransportPayload => "传输载荷",
        ByteViewSource.ReassembledStream => "重组流",
        ByteViewSource.DecryptedAppLayer => "解密后明文",
        _ => "改包预览",
    };

    /// <summary>切换每行字节数（8 / 16 / 32）。</summary>
    /// <param name="bytesPerRow">每行字节数。</param>
    private void SetBytesPerRow(int bytesPerRow)
    {
        if (_bytesPerRow == bytesPerRow)
        {
            StyleRowChips();
            return;
        }

        _bytesPerRow = bytesPerRow;
        StyleRowChips();
        Rebuild();
    }

    /// <summary>切换文本列编码（Auto / UTF-8 / ASCII / Latin-1）。</summary>
    /// <param name="encoding">目标编码。</param>
    private void SetEncoding(ByteTextEncoding encoding)
    {
        if (_encoding == encoding)
        {
            return;
        }

        _encoding = encoding;
        SyncDropdowns();
        StyleRowChips();
        Rebuild();
    }

    private void ToggleCase()
    {
        _upperCase = !_upperCase;
        StyleRowChips();
        Rebuild();
    }

    /// <summary>切换 Hex 列排列：宽松（每字节 2 位 + 空格、8B 分组）/ 紧凑（原型「格式化 · 2 位+空格」开关）。</summary>
    private void ToggleSpaced()
    {
        _spaced = !_spaced;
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

        var rangeOffset = 0;
        var rangeLength = 0;
        var hadRange = _hex.HasSelection
            && HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out rangeOffset, out rangeLength);
        _dump = HexDumpFormatter.Build(dump.Bytes, _bytesPerRow, _encoding, _upperCase, _offsetBase, _spaced);
        ApplyHexText();
        if (hadRange && HexDumpFormatter.TrySelectRange(_dump, rangeOffset, rangeLength, out var start, out var end))
        {
            // 各档位重排后按原字节区间重新定位选区（字符索引随列宽变化，不能直接沿用）
            _hex.SetSelection(start, end);
        }

        RunFind(reset: false);
        UpdateHexStatus();
        AutoFitHex();
    }

    /// <summary>
    /// 字节区宽度自适应：保持用户选择的每行字节数（默认 16），只把字号按可用宽度等比缩小（下限 0.72），
    /// 再放不下则由 ScrollViewer 出横向滚动条，避免窄坞时溢出堆叠。
    /// </summary>
    private void AutoFitHex()
    {
        var width = _hexScroll.Bounds.Width;
        if (width <= 40)
        {
            return;
        }

        _hex.FitWidth(width - 24); // 纵向滚动条 + 内边距余量
    }

    /// <summary>开关协议分区色带（§24.2（4））：关闭即回到纯文本转储。</summary>
    private void ToggleBand()
    {
        _bandOn = !_bandOn;
        StyleRowChips();
        ApplyHexText();
        UpdateLegend();
    }

    /// <summary>开关「明文显示」：允许选择解密后明文来源（服务端不可用时仍只显示原因）。</summary>
    private void ToggleReveal()
    {
        _reveal = !_reveal;
        UpdateSourceChoices();
        if (!_reveal && _source == ByteViewSource.DecryptedAppLayer)
        {
            SetSource(ByteViewSource.RawFrame);
        }

        StyleRowChips();
    }

    /// <summary>工具栏「查找」开关：打开 / 关闭查找条。</summary>
    private void ToggleFind()
    {
        if (_findOpen)
        {
            CloseFind();
        }
        else
        {
            OpenFind();
        }
    }

    /// <summary>切换查找模式（自动 / Hex / 文本），有查询时立即重算命中。</summary>
    /// <param name="mode">目标模式。</param>
    private void SetFindMode(HexFindMode mode)
    {
        if (_findMode == mode)
        {
            return;
        }

        _findMode = mode;
        StyleFindModes();
        if (!string.IsNullOrWhiteSpace(_findInput.Text))
        {
            RunFind(reset: true);
        }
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
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(2),
                Background = BandBrush(region.Kind),
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(Ui.Text($"{RegionLabel(region.Kind)} · {RangeText(region)}（{region.Length} B）", 9.5, Ui.P.Muted, mono: true));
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
            ? $"0x{range.Offset:X4}–0x{last:X4}"
            : $"{range.Offset}–{last}";
    }

    private static string RegionLabel(ByteRegionKind kind) => kind switch
    {
        ByteRegionKind.Link => "链路",
        ByteRegionKind.Network => "网络",
        ByteRegionKind.Transport => "传输",
        ByteRegionKind.App => "应用",
        ByteRegionKind.PacketContribution => "本包",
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
        ByteRegionKind.PacketContribution => Ui.P.AccentSoft,
        _ => Ui.P.TagPurpleBg,
    };

    /// <summary>按当前状态刷新工具栏：每行 8/16/32 分段、开关文案与选中态、下拉选中项、查找模式。</summary>
    private void StyleRowChips()
    {
        foreach (var (size, label) in _rowLabels)
        {
            StyleSegment(label, size == _bytesPerRow);
        }

        _caseLabel.Text = _upperCase ? "Hex 大写" : "Hex 小写";
        _offsetLabel.Text = _offsetBase == 10 ? "偏移：十进制" : "偏移：十六进制";
        StyleToggle(_caseLabel, _upperCase);
        StyleToggle(_spacedLabel, _spaced);
        StyleToggle(_offsetLabel, _offsetBase == 10);
        StyleToggle(_bandLabel, _bandOn);
        StyleToggle(_revealLabel, _reveal);
        StyleToggle(_findToggleLabel, _findOpen);
        StyleFindModes();
        SyncDropdowns();
    }

    /// <summary>按当前查找模式高亮模式段（自动 / Hex / 文本）。</summary>
    private void StyleFindModes()
    {
        foreach (var (mode, label) in _findModeLabels)
        {
            StyleSegment(label, mode == _findMode);
        }
    }

    /// <summary>分段按钮样式（原型 .seg-mini .seg-btn：选中为主色底 + 反白字，未选为透明底 + 弱化字）。</summary>
    private void StyleSegment(TextBlock label, bool on)
    {
        label.Foreground = on ? Ui.P.AccentFg : Ui.P.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        if (_chipBorders.TryGetValue(label, out var border))
        {
            border.Background = on ? Ui.P.Accent : Ui.P.Transparent;
        }
    }

    /// <summary>开关按钮样式（原型 .bin-tgl：开启为主色浅底 + 透明描边 + 主色字，关闭为白底 + 描边 + 弱化字）。</summary>
    private void StyleToggle(TextBlock label, bool on)
    {
        label.Foreground = on ? Ui.P.AccentText : Ui.P.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        if (_chipBorders.TryGetValue(label, out var border))
        {
            border.Background = on ? Ui.P.AccentSoft : Ui.P.Surface;
            border.BorderBrush = on ? Ui.P.Transparent : Ui.P.Border;
            border.BorderThickness = new Thickness(1);
        }
    }

    private void ResetFind()
    {
        _find = new HexFindResult([], 0, false);
        _findError = null;
        _findIndex = -1;
        _findCount.Text = string.Empty;
    }

    /// <summary>按当前查询重算命中；<paramref name="reset"/> 为 true 时回到第一处命中。</summary>
    /// <param name="reset">是否重置到第一处。</param>
    private void RunFind(bool reset)
    {
        _find = HexDumpFormatter.Find(_dump, _findInput.Text, _findMode, out _findError);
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
        StyleRowChips();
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

    /// <summary>Esc / 工具栏「查找」：关闭查找条（保留当前选区与命中高亮）。</summary>
    /// <returns>是否已响应（未打开时返回 <c>false</c>，避免吞掉别处的 Esc）。</returns>
    public bool CloseFind()
    {
        if (!_findOpen)
        {
            return false;
        }

        _findOpen = false;
        ApplyFindVisibility();
        StyleRowChips();
        return true;
    }

    /// <summary>查找条只在字节视图且已用 Ctrl+F 打开时显示。</summary>
    private void ApplyFindVisibility() => _findBand.IsVisible = _hexMode && _findOpen;

    private void UpdateFindLabel()
    {
        if (_findError is { Length: > 0 } error)
        {
            _findCount.Foreground = Ui.P.BadFg;
            _findCount.Text = error;
            return;
        }

        _findCount.Foreground = Ui.P.Muted;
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

    /// <summary>渲染备注区（原型 .binv-notes）：每条备注一个 chip（粗体「备注」+ 区间 · 文本，点即选中并滚动）。</summary>
    private void UpdateNotes()
    {
        _noteChips.Children.Clear();
        _noteArea.IsVisible = _hexMode;
        _noteChips.IsVisible = _hexMode && _notes.Count > 0;
        if (!_hexMode)
        {
            return;
        }

        foreach (var note in _notes)
        {
            var current = note;
            var row = Ui.HStack(4);
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(Ui.Text("备注", 9.5, Ui.P.Text, FontWeight.SemiBold));
            row.Children.Add(Ui.Text($"{RangeText(current.Anchor.Range)} · {Summary(current.Text)}", 9.5, Ui.P.Muted, mono: false, ellipsis: true));
            var select = Ui.Clickable(row, () => _ = _host.RunSafeAsync(() => SelectNoteAsync(current)), bg: Ui.P.Surface, border: Ui.P.Border, radius: 5, padding: new Thickness(6, 2, 6, 2));
            var delete = Ui.Clickable(Ui.Text("×", 10, Ui.P.Muted), () => _ = _host.RunSafeAsync(() => RemoveNoteAsync(current)), radius: 4, padding: new Thickness(4, 0, 2, 0));
            var chip = Ui.HStack(1);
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

    /// <summary>
    /// 为整包添加备注（右键「添加备注…」F2）：切到字节视图、选中当前窗口全部字节后打开备注编辑条；
    /// 字节尚未载入时记下待办，载入完成后自动打开。
    /// </summary>
    public void OpenPacketNote()
    {
        if (!_hexMode)
        {
            SetHexMode(true);
        }

        _pendingPacketNote = true;
        CompletePendingPacketNote();
    }

    /// <summary>字节载入完成后补做「整包备注」：全选当前窗口字节并打开编辑条。</summary>
    private void CompletePendingPacketNote()
    {
        if (!_pendingPacketNote || _dump is not { Bytes.Length: > 0 } dump)
        {
            return;
        }

        _pendingPacketNote = false;
        if (HexDumpFormatter.TrySelectRange(dump, 0, dump.Bytes.Length, out var start, out var end))
        {
            _hex.SetSelection(start, end);
            UpdateHexStatus();
        }

        OpenNoteEditor();
    }

    /// <summary>打开备注编辑条：无选区时只提示，不弹输入框。</summary>
    private void OpenNoteEditor()
    {
        if (_dump is not { Bytes.Length: > 0 } dump || !HasHexSelection ||
            !HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length))
        {
            _hexStatus.Text = "请先在二进制列或文本列选择字节 / 字符（Shift+点击扩选），再添加备注";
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

    /// <summary>选区信息条（原型 .binv-selinfo）：偏移区间、长度、十六进制与文本片段（无选区时显示提示）。</summary>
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
            _hexStatus.Text = $"未选中字节 · 点击字节或字符（Shift+点击扩选）· 来源：{SourceLabel(_source)}";
            return;
        }

        var slice = dump.Bytes.AsSpan(offset, length);
        var hex = HexFormat.ToHex(slice[..Math.Min(8, slice.Length)], _upperCase);
        var text = HexFormat.ToText(slice[..Math.Min(20, slice.Length)], _encoding, out _, out _).ReplaceLineEndings(" ").Trim();
        var abs = offset + _windowOffset;
        var last = abs + length - 1;
        var range = _offsetBase == 10
            ? $"{abs}–{last}"
            : $"0x{abs:X4}–0x{last:X4}";
        _hexStatus.Text =
            $"偏移 {range} · {length} 字节 · {hex}{(slice.Length > 8 ? " …" : string.Empty)} · 文本「{(text.Length == 0 ? "—" : text)}」 · 来源 {SourceLabel(_source)}";
    }

    /// <summary>字节区右键：有选区时弹「载荷选区」菜单（§24.2）；无选区不弹（与工具条一致）。</summary>
    private void OnHexPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_hexMode || !HasHexSelection ||
            !e.GetCurrentPoint(_hex).Properties.IsRightButtonPressed)
        {
            return;
        }

        e.Handled = true;
        _ = _host.RunSafeAsync(ShowPayloadMenuAsync);
    }

    /// <summary>
    /// 载荷选区菜单（原型 payloadMenuItems 10 项）：目标 = 包 + 字节区间，项来自 <c>ShowContextMenuUseCase</c>，
    /// 按原型顺序渲染（图标 / 快捷键 / 禁用原因）；本坞没有落点的项（字段帮助需知识面板、改包草案需规则通道）置灰并说明原因。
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

        var items = model.Items
            .Where(item => item.CommandId != "viewer.find.open")
            .Select(PayloadCapability)
            .ToList();
        if (items.Count == 0)
        {
            return;
        }

        var commandId = await ContextMenuView.ShowAsync(_hex, items).ConfigureAwait(true);
        if (commandId is null)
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
                FindNextFromSelection(bytes, offset);
                break;
            case "payload.copy.hex":
                await _host.CopyAsync(HexFormat.ToHex(bytes, _upperCase)).ConfigureAwait(true);
                break;
            case "payload.copy.hex.offsets":
                await _host.CopyAsync(HexWithOffsets(bytes, offset + _windowOffset)).ConfigureAwait(true);
                break;
            case "payload.copy.text":
                await _host.CopyAsync(HexFormat.ToText(bytes, _encoding, out _, out _)).ConfigureAwait(true);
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
        }
    }

    /// <summary>本坞能落地的载荷命令；其余（字段帮助 / 改包草案）保持禁用并在右侧给出原因。</summary>
    private static ContextMenuItem PayloadCapability(ContextMenuItem item)
    {
        if (item.State is ContextMenuItemState.Disabled or ContextMenuItemState.CheckedDisabled)
        {
            return item;
        }

        return item.CommandId is
            "payload.binary.open" or "payload.find.next" or "payload.note.add" or
            "payload.copy.hex" or "payload.copy.hex.offsets" or "payload.copy.text" or
            "payload.copy.carray" or "payload.copy.base64"
            ? item
            : item with
            {
                State = ContextMenuItemState.Disabled,
                DisabledReason = item.CommandId switch
                {
                    "payload.field.explain" => "知识模块未加载，请先启用知识助手。",
                    "payload.modify.draft" => "当前详情坞没有改包入口",
                    _ => "当前页面不可用",
                },
            };
    }

    /// <summary>「查找下一处相同字节」（F3）：以选区字节为 Hex 查询，打开查找条并跳到下一处命中（循环回绕）。</summary>
    /// <param name="bytes">选区字节。</param>
    /// <param name="offset">选区起点（当前窗口内偏移）。</param>
    private void FindNextFromSelection(byte[] bytes, int offset)
    {
        _findOpen = true;
        ApplyFindVisibility();
        _findMode = HexFindMode.Hex;
        var query = HexFormat.ToHex(bytes, _upperCase);
        if (!string.Equals(_findInput.Text, query, StringComparison.Ordinal))
        {
            _findInput.Text = query; // TextChanged 会按 Hex 模式重算命中并选中第一处
        }
        else
        {
            RunFind(reset: true);
        }

        if (_find.Offsets.Count > 1)
        {
            var current = -1;
            for (var i = 0; i < _find.Offsets.Count; i++)
            {
                if (_find.Offsets[i] == offset)
                {
                    current = i;
                    break;
                }
            }

            _findIndex = (Math.Max(current, -1) + 1) % _find.Offsets.Count;
            UpdateFindLabel();
            SelectHit(_find.Offsets[_findIndex]);
        }

        StyleRowChips();
    }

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

    /// <summary>Ctrl+C / 树视图「复制详情」：字节视图复制选区十六进制（无选区则整份转储），协议树视图复制树文本。</summary>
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

    /// <summary>工具栏「复制 Hex」：有选区复制选区字节十六进制，否则复制整份转储文本。</summary>
    private Task CopyHexAsync()
    {
        if (_dump is not { } dump)
        {
            return Task.CompletedTask;
        }

        return HasHexSelection && HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length)
            ? _host.CopyAsync(HexFormat.ToHex(dump.Bytes.AsSpan(offset, length), _upperCase))
            : _host.CopyAsync(dump.Text);
    }

    /// <summary>工具栏「复制文本」：按当前编码取选区（无选区取整窗字节）的文本列内容。</summary>
    private Task CopyTextAsync()
    {
        if (_dump is not { } dump)
        {
            return Task.CompletedTask;
        }

        var bytes = HasHexSelection && HexDumpFormatter.TryMapSelection(dump, _hex.SelectionStart, _hex.SelectionEnd, out var offset, out var length)
            ? dump.Bytes.AsSpan(offset, length).ToArray()
            : dump.Bytes;
        return _host.CopyAsync(HexFormat.ToText(bytes, _encoding, out _, out _));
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

    /// <summary>是否有选区（虚拟化控件起点小于终点）。</summary>
    private bool HasHexSelection => _hex.HasSelection;

    private static SelectableTextBlock ValueText() => new()
    {
        Text = "—",
        FontSize = 11,
        Foreground = Ui.P.Text,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Left,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static void AddKv(Grid grid, int row, string label, Control value, int column = 0)
    {
        var key = Ui.Text(label, 10.5, Ui.P.Muted);
        key.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(key, row);
        Grid.SetColumn(key, column);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, column + 1);
        grid.Children.Add(key);
        grid.Children.Add(value);
    }
}
