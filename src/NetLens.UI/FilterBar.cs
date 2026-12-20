namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;

/// <summary>
/// 筛选栏（原型 <c>renderFilterbar</c>）：方向 / 协议 / 状态 chips + 清空筛选。
/// 只影响显示（CH22）：筛选条件交给 <see cref="PacketFilter"/> 过滤视图行，不丢包、不改序号。
/// </summary>
internal sealed class FilterBar
{
    private readonly PacketFilter _filter = new();
    private readonly List<Chip> _chips = [];
    private readonly TextBlock _dirAll;
    private readonly TextBlock _dirOut;
    private readonly TextBlock _dirIn;
    private readonly TextBlock _protoTcp;
    private readonly TextBlock _protoUdp;
    private readonly TextBlock _protoHttp;
    private readonly TextBlock _statusAll;
    private readonly TextBlock _statusPass;
    private readonly TextBlock _statusBlocked;
    private readonly TextBlock _statusModified;
    private readonly TextBlock _statusDropped;
    private readonly TextBox _exprBox;

    /// <summary>构造筛选栏。</summary>
    public FilterBar()
    {
        var palette = Ui.P;
        _exprBox = Ui.Input(watermark: "显示过滤，如 tcp.port == 443 && tls", mono: true, height: 20);
        _exprBox.Width = 220;
        _exprBox.VerticalAlignment = VerticalAlignment.Center;
        _exprBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ExpressionApplied?.Invoke();
            }
        };
        var row = Ui.HStack(2);
        row.Margin = new Thickness(9, 0, 9, 0);
        row.Children.Add(Caption("显示过滤"));
        row.Children.Add(_exprBox);
        var apply = Ui.Clickable(
            Ui.Text("应用", 10.5, palette.AccentText, FontWeight.SemiBold),
            () => ExpressionApplied?.Invoke(),
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        row.Children.Add(apply);
        var clearExpr = Ui.Clickable(
            Ui.Text("清除", 10.5, palette.Muted),
            () =>
            {
                if (string.IsNullOrWhiteSpace(_exprBox.Text))
                {
                    return;
                }

                _exprBox.Text = string.Empty;
                ExpressionApplied?.Invoke();
            },
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        row.Children.Add(clearExpr);
        row.Children.Add(Separator());

        row.Children.Add(Caption("方向"));
        AddChip(row, "全部", () => _filter.Direction == "all", () => _filter.Direction = "all", out _dirAll);
        AddChip(row, "发送", () => _filter.Direction == "out", () => _filter.Direction = "out", out _dirOut);
        AddChip(row, "接收", () => _filter.Direction == "in", () => _filter.Direction = "in", out _dirIn);
        row.Children.Add(Separator());
        row.Children.Add(Caption("协议"));
        AddChip(row, "全部", () => _filter.Protocol == "all", () => _filter.Protocol = "all", out _);
        AddChip(row, "TCP", () => _filter.Protocol == "tcp", () => _filter.Protocol = "tcp", out _protoTcp);
        AddChip(row, "UDP", () => _filter.Protocol == "udp", () => _filter.Protocol = "udp", out _protoUdp);
        AddChip(row, "HTTP", () => _filter.Protocol == "http", () => _filter.Protocol = "http", out _protoHttp);
        row.Children.Add(Separator());
        row.Children.Add(Caption("状态"));
        AddChip(row, "全部", () => _filter.Status == "all", () => _filter.Status = "all", out _statusAll);
        AddChip(row, "放行", () => _filter.Status == "pass", () => _filter.Status = "pass", out _statusPass);
        AddChip(row, "已拦截", () => _filter.Status == "blocked", () => _filter.Status = "blocked", out _statusBlocked);
        AddChip(row, "已修改", () => _filter.Status == "modified", () => _filter.Status = "modified", out _statusModified);
        AddChip(row, "已丢弃", () => _filter.Status == "dropped", () => _filter.Status = "dropped", out _statusDropped);
        row.Children.Add(Separator());
        var clear = Ui.Clickable(
            Ui.Text("清空筛选", 10.5, palette.Muted),
            () =>
            {
                _filter.Reset();
                var hadExpression = !string.IsNullOrWhiteSpace(_exprBox.Text);
                _exprBox.Text = string.Empty;
                RefreshChips();
                Changed?.Invoke();
                if (hadExpression)
                {
                    ExpressionApplied?.Invoke();
                }
            },
            radius: 999,
            padding: new Thickness(8, 3, 8, 3));
        row.Children.Add(clear);

        var scroll = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Height = 29,
        };
        Root = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = scroll,
        };
    }

    /// <summary>筛选条件变化（由页面订阅后重新计算视图数据）。</summary>
    public event Action? Changed;

    /// <summary>显示过滤表达式已提交（点击「应用」、回车、清除或清空筛选）；由页面订阅后调用查询层重算包表。</summary>
    public event Action? ExpressionApplied;

    /// <summary>显示过滤表达式输入文本（空表示不过滤）。</summary>
    public string DisplayExpression
    {
        get => _exprBox.Text ?? string.Empty;
        set => _exprBox.Text = value ?? string.Empty;
    }

    /// <summary>筛选栏根控件。</summary>
    public Border Root { get; }

    /// <summary>当前筛选条件。</summary>
    public PacketFilter Filter => _filter;

    /// <summary>按全量包刷新各 chip 的计数与选中态。</summary>
    /// <param name="all">当前通道的全量包（过滤前）。</param>
    public void Refresh(IReadOnlyList<PacketRowDto> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        var outCount = 0;
        var inCount = 0;
        var tcp = 0;
        var udp = 0;
        var http = 0;
        var pass = 0;
        var blocked = 0;
        var modified = 0;
        var dropped = 0;
        foreach (var packet in all)
        {
            if (packet.Direction == PacketDirection.Outbound)
            {
                outCount++;
            }
            else if (packet.Direction == PacketDirection.Inbound)
            {
                inCount++;
            }

            var transport = TrafficAnalysis.ParseFlow(packet.Flow).Transport;
            if (transport == "TCP")
            {
                tcp++;
            }
            else if (transport == "UDP")
            {
                udp++;
            }

            if (TrafficAnalysis.IsHttp(packet))
            {
                http++;
            }

            switch (TrafficAnalysis.VerdictKey(packet.Verdict))
            {
                case "blocked":
                    blocked++;
                    break;
                case "modified":
                    modified++;
                    break;
                case "dropped":
                    dropped++;
                    break;
                default:
                    pass++;
                    break;
            }
        }

        _dirAll.Text = Count(all.Count);
        _dirOut.Text = Count(outCount);
        _dirIn.Text = Count(inCount);
        _protoTcp.Text = Count(tcp);
        _protoUdp.Text = Count(udp);
        _protoHttp.Text = Count(http);
        _statusAll.Text = Count(all.Count);
        _statusPass.Text = Count(pass);
        _statusBlocked.Text = Count(blocked);
        _statusModified.Text = Count(modified);
        _statusDropped.Text = Count(dropped);
        RefreshChips();
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static TextBlock Caption(string text)
    {
        var block = Ui.Text(text, 10.5, Ui.P.Muted);
        block.Margin = new Thickness(4, 0, 2, 0);
        return block;
    }

    private static Border Separator() => new()
    {
        Width = 1,
        Height = 12,
        Background = Ui.P.Divider,
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void AddChip(StackPanel row, string label, Func<bool> isSelected, Action onClick, out TextBlock countBlock)
    {
        var palette = Ui.P;
        var labelBlock = Ui.Text(label, 10.5, palette.Muted);
        countBlock = Ui.Text(string.Empty, 9.5, palette.Muted, mono: true);
        var content = Ui.HStack(4);
        content.Children.Add(labelBlock);
        content.Children.Add(countBlock);
        var chip = new Chip
        {
            Root = new Border
            {
                Child = content,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(8, 0, 8, 0),
                Height = 20,
                Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
            },
            Label = labelBlock,
            Count = countBlock,
            IsSelected = isSelected,
        };
        chip.Root.PointerEntered += (_, _) =>
        {
            if (!isSelected())
            {
                chip.Root.Background = palette.Hover;
            }
        };
        chip.Root.PointerExited += (_, _) =>
        {
            if (!isSelected())
            {
                chip.Root.Background = palette.Transparent;
            }
        };
        chip.Root.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(chip.Root).Properties.IsLeftButtonPressed)
            {
                return;
            }

            onClick();
            RefreshChips();
            Changed?.Invoke();
            e.Handled = true;
        };
        chip.Apply();
        row.Children.Add(chip.Root);
        _chips.Add(chip);
    }

    private void RefreshChips()
    {
        foreach (var chip in _chips)
        {
            chip.Apply();
        }
    }

    private sealed class Chip
    {
        private static readonly FontWeight Normal = FontWeight.Normal;

        public required Border Root { get; init; }

        public required TextBlock Label { get; init; }

        public required TextBlock Count { get; init; }

        public required Func<bool> IsSelected { get; init; }

        public void Apply()
        {
            var palette = Ui.P;
            var selected = IsSelected();
            Root.Background = selected ? palette.AccentSoft : palette.Transparent;
            Label.Foreground = selected ? palette.AccentText : palette.Muted;
            Label.FontWeight = selected ? FontWeight.SemiBold : Normal;
            Count.Foreground = selected ? palette.AccentText : palette.Muted;
        }
    }
}
