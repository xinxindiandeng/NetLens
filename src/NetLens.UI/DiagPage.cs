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
/// 归属诊断页（原型 <c>renderDiagDesktop</c>）：服务诊断卡（组件可用性 / 过滤模式 / 计数 / 建议 / 流归属表快照，
/// 来自 <see cref="AttributionDiagnosticsViewModel"/>，只读不展示载荷）+ 包数据指标卡 + 归属分布 + 异常明细。
/// 包数据优先取实时抓包，其次取当前导入会话；无进程归属证据时未归属显示 100%，不伪造 Exact/High 占比。
/// </summary>
internal sealed class DiagPage
{
    private readonly CaptureViewModel _capture;
    private readonly MainViewModel _library;
    private readonly IUiDispatcher _dispatcher;
    private readonly AttributionDiagnosticsViewModel? _diagnostics;
    private readonly StackPanel _content = new() { Spacing = 12 };
    private bool _posted;

    /// <summary>构建归属诊断页。</summary>
    /// <param name="capture">实时抓包视图模型。</param>
    /// <param name="library">会话与包视图模型。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    /// <param name="diagnostics">归属诊断视图模型（可空；为空时服务诊断卡展示未接入提示）。</param>
    public DiagPage(
        CaptureViewModel capture,
        MainViewModel library,
        IUiDispatcher dispatcher,
        AttributionDiagnosticsViewModel? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _capture = capture;
        _library = library;
        _dispatcher = dispatcher;
        _diagnostics = diagnostics;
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
        if (_diagnostics is not null)
        {
            _diagnostics.PropertyChanged += OnDiagnosticsChanged;
        }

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

    private void OnDiagnosticsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AttributionDiagnosticsViewModel.Diagnostics)
            or nameof(AttributionDiagnosticsViewModel.TopFlows)
            or nameof(AttributionDiagnosticsViewModel.StatusText)
            or nameof(AttributionDiagnosticsViewModel.IsRefreshing)
            or nameof(AttributionDiagnosticsViewModel.IsExporting))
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

        if (_diagnostics is not null)
        {
            _content.Children.Add(BuildDiagnosticsToolbar(_diagnostics));
        }

        // 服务诊断（只读）：平台/路径、组件可用性、过滤模式、计数、建议、流归属表快照。
        _content.Children.Add(BuildServiceDiagnostics());

        // 指标卡
        var metrics = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*"), ColumnSpacing = 10 };
        var cards = new (string Key, string Value, string Sub, bool Good)[]
        {
            ("已捕获包", total.ToString(CultureInfo.InvariantCulture), "当前数据源全部包", false),
            ("会话 / 流", flows.ToString(CultureInfo.InvariantCulture), "按传输层 + 端点对聚合", false),
            ("专家告警", expertSum.ToString(CultureInfo.InvariantCulture), "解析专家条目总数", false),
            ("异常包", abnormal.ToString(CultureInfo.InvariantCulture), "含至少 1 条专家信息", abnormal == 0),
            ("未归属（包列表）", total == 0 ? "—" : "100%", "包 DTO 未携带逐包归属列", false),
            ("迟到包", "—", "当前 DTO 未携带迟到标记", false),
        };
        for (var i = 0; i < cards.Length; i++)
        {
            var card = MetricCard(cards[i].Key, cards[i].Value, cards[i].Sub, cards[i].Good);
            Grid.SetColumn(card, i);
            metrics.Children.Add(card);
        }

        _content.Children.Add(metrics);

        // 流归属表快照 + 归属分布
        _content.Children.Add(BuildTopFlows());
        _content.Children.Add(BuildDistribution(total));

        // 异常明细
        _content.Children.Add(BuildAnomalies(packets));
    }

    private static Border BuildDiagnosticsToolbar(AttributionDiagnosticsViewModel diagnostics)
    {
        var palette = Ui.P;
        var stack = Ui.VStack(6);
        var row = Ui.HStack(8);
        row.Children.Add(ToolbarButton("刷新诊断", () => diagnostics.RefreshCommand.Execute(null), !diagnostics.IsRefreshing));
        row.Children.Add(ToolbarButton("导出诊断包", () => diagnostics.ExportDiagnosticsCommand.Execute(null), !diagnostics.IsExporting));
        row.Children.Add(ToolbarButton("组件指南", () => diagnostics.OpenComponentGuideCommand.Execute(null), true));
        if (diagnostics.IsRefreshing)
        {
            row.Children.Add(Ui.Tag("刷新中…", palette.TagAmberBg, palette.TagAmberFg, 10, 18, 3));
        }

        if (diagnostics.IsExporting)
        {
            row.Children.Add(Ui.Tag("导出中…", palette.TagAmberBg, palette.TagAmberFg, 10, 18, 3));
        }

        stack.Children.Add(row);
        stack.Children.Add(Ui.Text(diagnostics.StatusText, 10.5, palette.Muted, ellipsis: true));
        return Ui.Card(stack, new Thickness(12, 8, 12, 8));
    }

    private static Border ToolbarButton(string text, Action onClick, bool enabled)
    {
        var palette = Ui.P;
        var label = Ui.Text(text, 11, enabled ? palette.Text : palette.Muted);
        return Ui.Clickable(
            label,
            onClick,
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4),
            enabled: enabled);
    }

    private Border BuildServiceDiagnostics()
    {
        var palette = Ui.P;
        var stack = Ui.VStack(8);
        stack.Children.Add(Ui.Text("归属诊断（服务只读）", 11, palette.Muted, FontWeight.SemiBold));
        if (_diagnostics is null)
        {
            stack.Children.Add(Ui.Text("归属诊断视图模型未接入：无法读取组件可用性与活动过滤计数。", 10.5, palette.Muted, ellipsis: false));
            return Ui.Card(stack);
        }

        if (_diagnostics.Diagnostics is not { } d)
        {
            stack.Children.Add(Ui.Text("尚未读取诊断快照：点击上方「刷新诊断」探测组件可用性与当前过滤计数。", 10.5, palette.Muted, ellipsis: false));
            return Ui.Card(stack);
        }

        stack.Children.Add(KeyValueRow("平台", d.Platform));
        stack.Children.Add(KeyValueRow("抓包路径", d.CapturePath));
        stack.Children.Add(KeyValueRow("Flow 过滤模式", d.FlowFilterMode));
        stack.Children.Add(KeyValueRow(
            "关联会话",
            d.SessionId is { } sessionId
                ? $"#{sessionId.ToString(CultureInfo.InvariantCulture)}{(d.IsCapturing ? " · 抓包中" : " · 未在抓包")}"
                : "无（静态环境诊断）"));

        // 组件可用性标签
        var badges = new WrapPanel { Orientation = Orientation.Horizontal };
        badges.Children.Add(StatusTag("Npcap", d.NpcapAvailable));
        badges.Children.Add(StatusTag("ETW 兜底", d.EtwAvailable));
        badges.Children.Add(StatusTag("WinDivert NETWORK", d.WinDivertAvailable));
        badges.Children.Add(StatusTag("WinDivert FLOW", d.WinDivertFlowAvailable));
        badges.Children.Add(StatusTag("系统连接表", d.ConnectionTableAvailable));
        badges.Children.Add(StatusTag("应用目录", d.CatalogAvailable));
        stack.Children.Add(badges);

        // 计数行
        var counters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*"), ColumnSpacing = 8 };
        var items = new (string Key, string Value, IBrush Brush)[]
        {
            ("未归属率", d.UnknownRate.ToString("P1", CultureInfo.InvariantCulture), d.UnknownRate > 0.10 ? palette.BadFg : palette.Text),
            ("流归属表", d.FlowTableSize.ToString(CultureInfo.InvariantCulture), palette.Text),
            ("范围外丢弃", d.DroppedByScope.ToString(CultureInfo.InvariantCulture), palette.Text),
            ("未解析丢弃", d.DroppedUnresolved.ToString(CultureInfo.InvariantCulture), d.DroppedUnresolved > 0 ? palette.InfFg : palette.Text),
            ("ETW 兜底", d.EtwFallback.ToString(CultureInfo.InvariantCulture), palette.Text),
            ("保留 / 溢出的 Pending", $"{d.KeptPackets.ToString(CultureInfo.InvariantCulture)} / {d.PendingOverflows.ToString(CultureInfo.InvariantCulture)}", palette.Text),
        };
        for (var i = 0; i < items.Length; i++)
        {
            var cell = Ui.VStack(1);
            cell.Children.Add(Ui.Text(items[i].Key, 10, palette.Muted));
            cell.Children.Add(Ui.Text(items[i].Value, 14, items[i].Brush, FontWeight.SemiBold, mono: true));
            Grid.SetColumn(cell, i);
            counters.Children.Add(cell);
        }

        stack.Children.Add(counters);

        if (d.Hints.Count > 0)
        {
            var hints = Ui.VStack(4);
            hints.Children.Add(Ui.Text("建议", 10.5, palette.Muted, FontWeight.SemiBold));
            foreach (var hint in d.Hints)
            {
                if (!string.IsNullOrWhiteSpace(hint))
                {
                    hints.Children.Add(Ui.Text("· " + hint, 10.5, palette.Muted, ellipsis: false));
                }
            }

            stack.Children.Add(hints);
        }

        return Ui.Card(stack);
    }

    private Border BuildTopFlows()
    {
        var palette = Ui.P;
        var stack = Ui.VStack(8);
        var limit = _diagnostics?.TopFlowsLimit ?? AttributionDiagnosticsViewModel.DefaultTopFlows;
        stack.Children.Add(Ui.Text($"流归属表快照（TopFlows · 最多 {limit.ToString(CultureInfo.InvariantCulture)} 条）", 11, palette.Muted, FontWeight.SemiBold));
        var rows = _diagnostics?.TopFlows ?? [];
        if (rows.Count == 0)
        {
            stack.Children.Add(Ui.Text("当前没有流归属记录（未按应用抓包，或连接表 / ETW 尚未命中）。", 10.5, palette.Muted, ellipsis: false));
            return Ui.Card(stack);
        }

        const string Columns = "*,52,104,132,72,78";
        var headers = new[] { "流键（本地 → 远端）", "PID", "实例", "来源", "置信度", "更新" };
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Height = 24 };
        for (var i = 0; i < headers.Length; i++)
        {
            var block = Ui.Text(headers[i], 10.5, palette.Muted, FontWeight.SemiBold);
            block.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(block, i);
            headerRow.Children.Add(block);
        }

        stack.Children.Add(headerRow);
        foreach (var row in rows)
        {
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Height = 24 };
            AddCell(line, 0, Ui.Text(row.FlowKey, 10.5, palette.Text, mono: true, ellipsis: true));
            AddCell(line, 1, Ui.Text(row.Pid.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true));
            AddCell(line, 2, Ui.Text(row.InstanceKey, 10.5, palette.Muted, mono: true, ellipsis: true));
            AddCell(line, 3, Ui.Text(row.Source, 10.5, palette.Text, ellipsis: true));
            AddCell(line, 4, Ui.Text(row.Confidence, 10.5, row.Confidence == nameof(NetLens.Kernel.Models.AttributionConfidence.Inferred) ? palette.InfFg : palette.Text));
            AddCell(line, 5, Ui.Text(row.UpdatedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), 10.5, palette.Muted, mono: true));
            stack.Children.Add(line);
        }

        return Ui.Card(stack);
    }

    private static void AddCell(Grid row, int column, Control control)
    {
        control.Margin = new Thickness(6, 0, 6, 0);
        Grid.SetColumn(control, column);
        row.Children.Add(control);
    }

    private static Grid KeyValueRow(string key, string value)
    {
        var palette = Ui.P;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("108,*"), ColumnSpacing = 8 };
        var label = Ui.Text(key, 10.5, palette.Muted);
        var text = Ui.Text(value, 10.5, palette.Text, ellipsis: false);
        Grid.SetColumn(label, 0);
        Grid.SetColumn(text, 1);
        row.Children.Add(label);
        row.Children.Add(text);
        return row;
    }

    private static Border StatusTag(string name, bool available)
    {
        var palette = Ui.P;
        var text = $"{name}：{(available ? "可用" : "不可用")}";
        var tag = Ui.Tag(text, available ? palette.OkBg : palette.BadBg, available ? palette.OkFg : palette.BadFg, 10, 18, 3);
        tag.Margin = new Thickness(0, 0, 6, 4);
        return tag;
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
            "包列表 DTO 未携带逐包归属列，因此本图按「未归属」展示；真实未归属率、置信度分布（高置信/推断）与流归属表见上方《归属诊断（服务只读）》。",
            10.5,
            palette.Muted,
            ellipsis: false));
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
