namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.UI.Services;

/// <summary>
/// 归属诊断页（原型 <c>renderDiagDesktop</c>）：指标卡 + 归属分布 + 归属组件 + 异常明细。
/// 数据取实时抓包（优先）或当前导入会话的包；无进程归属证据时未归属显示 100%，不伪造 Exact/High 占比。
/// </summary>
internal sealed class DiagPage
{
    private readonly CaptureViewModel _capture;
    private readonly MainViewModel _library;
    private readonly IUiDispatcher _dispatcher;
    private readonly StackPanel _content = new() { Spacing = 12 };
    private bool _posted;

    /// <summary>构建归属诊断页。</summary>
    /// <param name="capture">实时抓包视图模型。</param>
    /// <param name="library">会话与包视图模型。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    public DiagPage(CaptureViewModel capture, MainViewModel library, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _capture = capture;
        _library = library;
        _dispatcher = dispatcher;
        var palette = Ui.P;
        Root = new Border
        {
            Background = palette.Bg,
            Child = new ScrollViewer
            {
                Content = _content,
                Padding = new Thickness(16),
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            },
        };
        _capture.Packets.CollectionChanged += OnPacketsChanged;
        _library.PacketRows.CollectionChanged += OnPacketsChanged;
        _capture.PropertyChanged += OnChanged;
        _library.PropertyChanged += OnChanged;
        Refresh();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    private void OnPacketsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.StatisticsText) or nameof(CaptureViewModel.DriverText) or nameof(MainViewModel.SelectedSession))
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
            Refresh();
        });
    }

    private void Refresh()
    {
        var palette = Ui.P;
        var packets = _capture.Packets.Count > 0 ? _capture.Packets.ToList() : _library.PacketRows.ToList();
        var source = _capture.Packets.Count > 0 ? "实时抓包" : (_library.SelectedSession is { } session ? $"会话 #{session.Id}「{session.Name}」" : "当前无数据");
        var total = packets.Count;
        var flows = TrafficAnalysis.Flows(packets, null).Count;
        var expertSum = packets.Sum(packet => (long)packet.ExpertCount);
        var abnormal = packets.Count(packet => packet.ExpertCount > 0);

        _content.Children.Clear();
        var title = Ui.HStack(8);
        title.Children.Add(Ui.Text("归属诊断", 16, palette.Text, FontWeight.SemiBold));
        title.Children.Add(Ui.Tag("数据源 · " + source, palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        _content.Children.Add(title);

        // 指标卡
        var metrics = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*"), ColumnSpacing = 10 };
        var cards = new (string Key, string Value, string Sub, bool Good)[]
        {
            ("已捕获包", total.ToString(CultureInfo.InvariantCulture), "当前数据源全部包", false),
            ("会话 / 流", flows.ToString(CultureInfo.InvariantCulture), "按传输层 + 端点对聚合", false),
            ("专家告警", expertSum.ToString(CultureInfo.InvariantCulture), "解析专家条目总数", false),
            ("异常包", abnormal.ToString(CultureInfo.InvariantCulture), "含至少 1 条专家信息", abnormal == 0),
            ("未归属", total == 0 ? "—" : "100%", "无进程归属证据", false),
            ("迟到包", "—", "当前 DTO 未携带迟到标记", false),
        };
        for (var i = 0; i < cards.Length; i++)
        {
            var card = MetricCard(cards[i].Key, cards[i].Value, cards[i].Sub, cards[i].Good);
            Grid.SetColumn(card, i);
            metrics.Children.Add(card);
        }

        _content.Children.Add(metrics);

        // 归属分布 + 归属组件
        var two = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
        var dist = BuildDistribution(total);
        Grid.SetColumn(dist, 0);
        var comps = BuildComponents();
        Grid.SetColumn(comps, 1);
        two.Children.Add(dist);
        two.Children.Add(comps);
        _content.Children.Add(two);

        // 异常明细
        _content.Children.Add(BuildAnomalies(packets));
    }

    private static Border MetricCard(string key, string value, string sub, bool good)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(2);
        stack.Children.Add(Ui.Text(key, 10.5, palette.Muted));
        stack.Children.Add(Ui.Text(value, 18, good ? palette.OkFg : palette.Text, FontWeight.SemiBold));
        stack.Children.Add(Ui.Text(sub, 10, palette.Muted, ellipsis: true));
        return Ui.Card(stack, new Thickness(12, 10, 12, 10));
    }

    private static Border BuildDistribution(int total)
    {
        var palette = Ui.P;
        var unknownPct = total == 0 ? 0 : 100;
        var bar = new Grid
        {
            Height = 8,
            ColumnDefinitions = new ColumnDefinitions("0.0001*,0.0001*,0.0001*,1*"),
        };
        var segments = new (IBrush Brush, string Label, string Value)[]
        {
            (palette.OkFg, "Exact（精确）", "0%"),
            (palette.TagBlueFg, "High（高）", "0%"),
            (palette.TagAmberFg, "Inferred（推断）", "0%"),
            (palette.TagSlateFg, "Unknown（未知）", total == 0 ? "0%" : $"{unknownPct.ToString(CultureInfo.InvariantCulture)}%"),
        };
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = new Border
            {
                Background = segments[i].Brush,
                CornerRadius = new CornerRadius(i == 0 || i == segments.Length - 1 ? 3 : 0),
            };
            Grid.SetColumn(segment, i);
            bar.Children.Add(segment);
        }

        var stack = Ui.VStack(8);
        stack.Children.Add(Ui.Text("归属分布（当前数据源）", 11, palette.Muted, FontWeight.SemiBold));
        stack.Children.Add(bar);
        var legend = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (brush, label, value) in segments)
        {
            var item = Ui.HStack(5);
            item.Margin = new Thickness(0, 0, 14, 4);
            item.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = brush });
            item.Children.Add(Ui.Text(label, 10.5, palette.Muted));
            item.Children.Add(Ui.Text(value, 10.5, palette.Text, FontWeight.SemiBold, mono: true));
            legend.Children.Add(item);
        }

        stack.Children.Add(legend);
        stack.Children.Add(Ui.Text(
            "进程归属证据（§21 PID / 套接字 / ETW）当前未随包持久化，因此全部流量按「未归属」统计；启用归属后此处按 Exact / High / Inferred / Unknown 分布。",
            10.5,
            palette.Muted,
            ellipsis: false));
        return Ui.Card(stack);
    }

    private Border BuildComponents()
    {
        var palette = Ui.P;
        var stack = Ui.VStack(8);
        stack.Children.Add(Ui.Text("归属组件 · 桌面", 11, palette.Muted, FontWeight.SemiBold));
        var rows = new (string Name, string Value, IBrush Dot)[]
        {
            ("进程归属（PID / 套接字）", "未启用", palette.TagSlateFg),
            ("ETW 网络归属源", "未启用", palette.TagSlateFg),
            ("应用目录", $"已加载 {_capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个运行中应用", palette.OkFg),
            ("实时归属证据", "仅实时路径提供，不落库", palette.TagAmberFg),
            ("离线地理库", "未安装（归属地按本地判定 + 未知）", palette.TagAmberFg),
        };
        foreach (var (name, value, dot) in rows)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
            var circle = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = dot };
            Grid.SetColumn(circle, 0);
            var label = Ui.Text(name, 11, palette.Text);
            Grid.SetColumn(label, 1);
            var val = Ui.Text(value, 10.5, palette.Muted, ellipsis: true);
            Grid.SetColumn(val, 2);
            row.Children.Add(circle);
            row.Children.Add(label);
            row.Children.Add(val);
            stack.Children.Add(row);
        }

        return Ui.Card(stack);
    }

    private static Border BuildAnomalies(IReadOnlyList<PacketRowDto> packets)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(8);
        stack.Children.Add(Ui.Text("异常明细：专家告警与未归属", 11, palette.Muted, FontWeight.SemiBold));
        var anomalies = packets.Where(packet => packet.ExpertCount > 0).Take(100).ToList();
        if (anomalies.Count == 0)
        {
            stack.Children.Add(Ui.Text("无异常记录（当前数据未发现专家告警；未归属流量见上方归属分布）。", 11, palette.Muted));
            return Ui.Card(stack);
        }

        var headers = new[] { "类型", "序号", "应用", "流", "说明" };
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("70,64,72,*,260"), Height = 26 };
        for (var i = 0; i < headers.Length; i++)
        {
            var block = Ui.Text(headers[i], 10.5, palette.Muted, FontWeight.SemiBold);
            block.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(block, i);
            headerRow.Children.Add(block);
        }

        stack.Children.Add(headerRow);
        foreach (var packet in anomalies)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("70,64,72,*,260"), Height = 26 };
            var type = Ui.ProtoTag("专家", "modified");
            type.HorizontalAlignment = HorizontalAlignment.Left;
            type.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(type, 0);
            var seq = Ui.Text($"#{packet.Sequence}", 10.5, palette.Text, mono: true);
            seq.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(seq, 1);
            var app = Ui.Text("未知", 10.5, palette.Muted);
            app.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(app, 2);
            var flow = Ui.Text(packet.Flow ?? "—", 10.5, palette.Text, mono: true, ellipsis: true);
            flow.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(flow, 3);
            var note = Ui.Text($"{packet.ExpertCount} 条专家信息 · 选中包查看协议树", 10.5, palette.Muted, ellipsis: true);
            note.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(note, 4);
            row.Children.Add(type);
            row.Children.Add(seq);
            row.Children.Add(app);
            row.Children.Add(flow);
            row.Children.Add(note);
            stack.Children.Add(row);
        }

        if (packets.Count(packet => packet.ExpertCount > 0) > anomalies.Count)
        {
            stack.Children.Add(Ui.Text($"仅显示前 {anomalies.Count.ToString(CultureInfo.InvariantCulture)} 条异常包。", 10, palette.Muted));
        }

        return Ui.Card(stack);
    }
}
