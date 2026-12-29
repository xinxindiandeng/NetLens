namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;

/// <summary>
/// 工作台查询行（原型 <c>.et-query</c>）：搜索图标 + 过滤表达式输入 + 查找 / 清空 + 快捷表达式 chips + 计数 + 右侧附加按钮。
/// 只影响显示（CH22）：表达式交给查询层重算包表，不丢包、不改序号。
/// </summary>
internal sealed class FilterBar
{
    private readonly PacketFilter _filter = new();
    private readonly TextBox _exprBox;
    private readonly Border _clearButton;
    private readonly List<(Border Root, TextBlock Label, string Expr)> _chips = [];
    private readonly TextBlock _count;
    private readonly StackPanel _rightHost;

    /// <summary>构造查询行。</summary>
    /// <param name="watermark">输入框占位符。</param>
    /// <param name="quickChips">快捷表达式（标签 / 表达式）。</param>
    public FilterBar(string watermark = "过滤表达式：tcp.port == 443 · ip.addr == 10.0.2.15 · dns · arp …", IReadOnlyList<(string Label, string Expr)>? quickChips = null)
    {
        var palette = Ui.P;
        _exprBox = new TextBox
        {
            FontSize = 11.5,
            FontFamily = Ui.MonoFont,
            Background = palette.Transparent,
            Foreground = palette.Text,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            Height = 26,
            VerticalContentAlignment = VerticalAlignment.Center,
            PlaceholderText = watermark,
            AcceptsReturn = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _exprBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ExpressionApplied?.Invoke();
            }
        };
        _clearButton = Ui.Clickable(
            Ui.Icon("x", 11, palette.Muted),
            () =>
            {
                if (string.IsNullOrEmpty(_exprBox.Text))
                {
                    return;
                }

                _exprBox.Text = string.Empty;
                ExpressionApplied?.Invoke();
            },
            radius: 4,
            padding: new Thickness(4, 2, 4, 2));
        _clearButton.IsVisible = false;
        _clearButton.VerticalAlignment = VerticalAlignment.Center;
        _exprBox.TextChanged += (_, _) =>
        {
            _clearButton.IsVisible = !string.IsNullOrEmpty(_exprBox.Text);
            RefreshChips();
        };

        var find = Ui.Clickable(
            Ui.Text("查找", 10.5, palette.AccentText, FontWeight.SemiBold),
            () => ExpressionApplied?.Invoke(),
            bg: palette.AccentSoft,
            radius: 4,
            padding: new Thickness(9, 3, 9, 3));
        find.VerticalAlignment = VerticalAlignment.Center;

        var inputArea = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 6,
            Height = 26,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var ico = Ui.Icon("search", 13, palette.Muted);
        ico.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ico, 0);
        Grid.SetColumn(_exprBox, 1);
        Grid.SetColumn(_clearButton, 2);
        inputArea.Children.Add(ico);
        inputArea.Children.Add(_exprBox);
        inputArea.Children.Add(_clearButton);

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1.3*,Auto,*,Auto,Auto"),
            ColumnSpacing = 8,
            Height = 38,
            Margin = new Thickness(10, 0, 8, 0),
        };
        Grid.SetColumn(inputArea, 0);
        Grid.SetColumn(find, 1);
        row.Children.Add(inputArea);
        row.Children.Add(find);

        if (quickChips is { Count: > 0 })
        {
            var chips = Ui.HStack(4);
            chips.VerticalAlignment = VerticalAlignment.Center;
            foreach (var (label, expr) in quickChips)
            {
                var labelBlock = Ui.Text(label, 10.5, palette.Muted);
                var chip = new Border
                {
                    Height = 20,
                    Padding = new Thickness(8, 0, 8, 0),
                    CornerRadius = new CornerRadius(999),
                    Background = palette.Transparent,
                    BorderBrush = palette.Border,
                    BorderThickness = new Thickness(1),
                    Cursor = new Cursor(StandardCursorType.Hand),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = labelBlock,
                };
                var captured = expr;
                chip.PointerEntered += (_, _) =>
                {
                    if (!IsChipOn(captured))
                    {
                        chip.Background = palette.Hover;
                    }
                };
                chip.PointerExited += (_, _) => RefreshChips();
                chip.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    _exprBox.Text = string.Equals(CurrentExpr, captured, StringComparison.OrdinalIgnoreCase) ? string.Empty : captured;
                    ExpressionApplied?.Invoke();
                    e.Handled = true;
                };
                _chips.Add((chip, labelBlock, expr));
                chips.Children.Add(chip);
            }

            var chipsScroll = new ScrollViewer
            {
                Content = chips,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(chipsScroll, 2);
            row.Children.Add(chipsScroll);
        }

        _count = Ui.Text("共 0 条", 10.5, palette.Muted);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Margin = new Thickness(4, 0, 2, 0);
        Grid.SetColumn(_count, 3);
        row.Children.Add(_count);

        _rightHost = Ui.HStack(4);
        _rightHost.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_rightHost, 4);
        row.Children.Add(_rightHost);

        Root = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = row,
        };
        RefreshChips();
    }

    /// <summary>显示过滤表达式已提交（点击「查找」、回车、清空或点击快捷 chip）；由页面订阅后调用查询层重算包表。</summary>
    public event Action? ExpressionApplied;

    /// <summary>显示过滤表达式输入文本（空表示不过滤）。</summary>
    public string DisplayExpression
    {
        get => _exprBox.Text ?? string.Empty;
        set
        {
            _exprBox.Text = value ?? string.Empty;
            _clearButton.IsVisible = !string.IsNullOrEmpty(_exprBox.Text);
            RefreshChips();
        }
    }

    /// <summary>查询行根控件。</summary>
    public Border Root { get; }

    /// <summary>当前筛选条件（方向 / 协议 / 状态；默认全放行）。</summary>
    public PacketFilter Filter => _filter;

    /// <summary>在查询行右侧追加控件（如「批量解码」/「工具」按钮）。</summary>
    /// <param name="control">附加控件。</param>
    public void AddRightExtra(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _rightHost.Children.Add(control);
    }

    /// <summary>更新计数文本（「共 N 条」；N 为表达式过滤后的条数）。</summary>
    /// <param name="count">条数。</param>
    public void SetCount(int count) =>
        _count.Text = $"共 {count.ToString(CultureInfo.InvariantCulture)} 条";

    /// <summary>保留接口：按全量包刷新（查询行只显示总数，由页面调用 <see cref="SetCount"/> 更新）。</summary>
    /// <param name="all">当前通道的全量包（过滤前）。</param>
    public void Refresh(IReadOnlyList<PacketRowDto> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        RefreshChips();
    }

    private string CurrentExpr => (_exprBox.Text ?? string.Empty).Trim();

    private bool IsChipOn(string expr) => string.Equals(CurrentExpr, expr, StringComparison.OrdinalIgnoreCase);

    private void RefreshChips()
    {
        var palette = Ui.P;
        foreach (var (root, label, expr) in _chips)
        {
            var on = IsChipOn(expr);
            root.Background = on ? palette.AccentSoft : palette.Transparent;
            root.BorderBrush = on ? palette.Accent : palette.Border;
            label.Foreground = on ? palette.AccentText : palette.Muted;
            label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }
}
