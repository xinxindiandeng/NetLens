namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;

/// <summary>
/// 右侧功能坞的「详情」面板（原型 <c>renderDetailPanel</c> §24）：包标题 + 标签 + 五元组/结论 +
/// 「协议树 / 字节」双视图（字节视图为 §24 的 Hex 转储简化落地，单次最多 4096 字节）+ 复制动作。
/// 空态显示引导文案（选择一条包查看详情）；协议树文本来自当前页视图模型的 <c>DetailText</c>。
/// </summary>
internal sealed class DetailDock
{
    private readonly MainWindow _host;
    private readonly Func<long, Task<PacketHexDto?>> _loadHex;
    private readonly TextBlock _title;
    private readonly WrapPanel _tags;
    private readonly TextBlock _time;
    private readonly TextBlock _flow;
    private readonly TextBlock _length;
    private readonly TextBlock _direction;
    private readonly TextBlock _verdict;
    private readonly TextBlock _experts;
    private readonly SelectableTextBlock _detail;
    private readonly SelectableTextBlock _hex;
    private readonly ScrollViewer _detailScroll;
    private readonly ScrollViewer _hexScroll;
    private readonly TextBlock _tabTreeLabel;
    private readonly TextBlock _tabHexLabel;
    private readonly TextBlock _hexInfo;
    private readonly TextBlock _copyLabel;
    private readonly TextBlock _footer;
    private readonly Grid _content;
    private readonly StackPanel _empty;
    private string _detailText = string.Empty;
    private string _channelText = "网卡通道";
    private bool _hexMode;
    private long? _hexLoadedId;
    private int _hexGeneration;

    /// <summary>构造详情面板。</summary>
    /// <param name="host">宿主窗口（复制动作与异常兜底）。</param>
    /// <param name="loadHex">按包 ID 读取原始字节（由当前页视图模型提供）。</param>
    public DetailDock(MainWindow host, Func<long, Task<PacketHexDto?>> loadHex)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(loadHex);
        _host = host;
        _loadHex = loadHex;
        var palette = Ui.P;

        _title = Ui.Text("包详情", 13, palette.Text, FontWeight.SemiBold);
        _tags = new WrapPanel { Orientation = Orientation.Horizontal };
        _time = ValueText();
        _flow = ValueText();
        _length = ValueText();
        _direction = ValueText();
        _verdict = ValueText();
        _experts = ValueText();

        var kv = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
            ColumnSpacing = 10,
        };
        AddKv(kv, 0, "时间", _time);
        AddKv(kv, 1, "流", _flow);
        AddKv(kv, 2, "长度", _length);
        AddKv(kv, 3, "方向", _direction);
        AddKv(kv, 4, "结论", _verdict);
        AddKv(kv, 5, "专家", _experts);

        _detail = new SelectableTextBlock
        {
            Text = string.Empty,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            Foreground = palette.Text,
            TextWrapping = TextWrapping.NoWrap,
        };
        _detailScroll = new ScrollViewer
        {
            Content = _detail,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        _hex = new SelectableTextBlock
        {
            Text = string.Empty,
            FontFamily = Ui.MonoFont,
            FontSize = 10.5,
            Foreground = palette.Text,
            TextWrapping = TextWrapping.NoWrap,
        };
        _hexScroll = new ScrollViewer
        {
            Content = _hex,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsVisible = false,
        };

        var bodyHost = new Grid();
        bodyHost.Children.Add(_detailScroll);
        bodyHost.Children.Add(_hexScroll);

        _tabTreeLabel = Ui.Text("协议树", 10.5, palette.Text, FontWeight.SemiBold);
        _tabHexLabel = Ui.Text("字节", 10.5, palette.Muted);
        var treeTab = Ui.Clickable(_tabTreeLabel, () => SetHexMode(false), radius: 4, padding: new Thickness(6, 2, 6, 2));
        var hexTab = Ui.Clickable(_tabHexLabel, () => SetHexMode(true), radius: 4, padding: new Thickness(6, 2, 6, 2));
        _hexInfo = Ui.Text(string.Empty, 9.5, palette.Muted, ellipsis: true);
        _hexInfo.HorizontalAlignment = HorizontalAlignment.Right;
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            ColumnSpacing = 2,
            Margin = new Thickness(0, 0, 0, 4),
        };
        Grid.SetColumn(treeTab, 0);
        Grid.SetColumn(hexTab, 1);
        Grid.SetColumn(_hexInfo, 3);
        header.Children.Add(treeTab);
        header.Children.Add(hexTab);
        header.Children.Add(_hexInfo);

        var noteGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        noteGrid.Children.Add(header);
        Grid.SetRow(bodyHost, 1);
        noteGrid.Children.Add(bodyHost);
        var note = new Border
        {
            Background = palette.SurfaceAlt,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 8),
            Child = noteGrid,
        };

        _copyLabel = Ui.Text("复制详情", 10.5, palette.Muted);
        var copy = Ui.Clickable(
            _copyLabel,
            () => _ = _host.RunSafeAsync(() => _host.CopyAsync(_hexMode ? _hex.Text ?? string.Empty : _detailText)),
            border: palette.Border,
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        copy.Margin = new Thickness(0, 0, 6, 0);
        var actions = Ui.HStack(6);
        actions.Children.Add(copy);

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
        _hex.Text = string.Empty;
        _hexInfo.Text = string.Empty;
        _content.IsVisible = false;
        _empty.IsVisible = true;
    }

    /// <summary>显示指定包的基本信息（协议树文本由 <see cref="SetDetail"/> 另行更新）。</summary>
    /// <param name="packet">包 DTO。</param>
    public void ShowPacket(PacketRowDto packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        Current = packet;
        _hexGeneration++;
        _hexLoadedId = null;
        _hex.Text = string.Empty;
        _hexInfo.Text = string.Empty;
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
        _detailText = "正在读取协议树…";
        _detail.Text = _detailText;
        if (_hexMode)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet));
        }
    }

    /// <summary>更新协议树文本。</summary>
    /// <param name="text">协议树文本。</param>
    public void SetDetail(string text)
    {
        _detailText = string.IsNullOrWhiteSpace(text) ? "（无协议树）" : text;
        _detail.Text = _detailText;
    }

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
        _tabTreeLabel.Foreground = hex ? palette.Muted : palette.Text;
        _tabTreeLabel.FontWeight = hex ? FontWeight.Normal : FontWeight.SemiBold;
        _tabHexLabel.Foreground = hex ? palette.Text : palette.Muted;
        _tabHexLabel.FontWeight = hex ? FontWeight.SemiBold : FontWeight.Normal;
        _copyLabel.Text = hex ? "复制字节" : "复制详情";
        _hexInfo.Text = string.Empty;
        if (hex && Current is { } packet && _hexLoadedId != packet.Id)
        {
            _ = _host.RunSafeAsync(() => LoadHexAsync(packet));
        }
    }

    private async Task LoadHexAsync(PacketRowDto packet)
    {
        var generation = ++_hexGeneration;
        _hexInfo.Text = "读取字节…";
        var dto = await _loadHex(packet.Id).ConfigureAwait(true);
        if (generation != _hexGeneration || !ReferenceEquals(Current, packet))
        {
            return;
        }

        if (dto is null)
        {
            _hexLoadedId = null;
            _hex.Text = "（读取字节失败）";
            _hexInfo.Text = "读取失败";
            return;
        }

        _hexLoadedId = packet.Id;
        _hex.Text = HexDumpFormatter.Format(dto.Hex);
        _hexInfo.Text = dto.Truncated
            ? $"显示前 {HexDumpFormatter.MaxBytes} B / 共 {dto.TotalBytes} B"
            : $"共 {dto.TotalBytes} B";
    }

    private static SelectableTextBlock ValueText() => new()
    {
        Text = "—",
        FontSize = 11,
        Foreground = Ui.P.Text,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Right,
        HorizontalAlignment = HorizontalAlignment.Right,
    };

    private static void AddKv(Grid grid, int row, string label, Control value)
    {
        var key = Ui.Text(label, 11, Ui.P.Muted);
        Grid.SetRow(key, row);
        Grid.SetColumn(key, 0);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(key);
        grid.Children.Add(value);
    }
}
