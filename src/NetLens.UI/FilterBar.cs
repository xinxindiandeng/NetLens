namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// 工作台查询行（原型 <c>.et-query</c>）：搜索图标 + 过滤表达式输入 + 查找 / 清空 + 快捷表达式 chips + 计数 + 右侧附加按钮。
/// 纯视图：绑定 <see cref="FilterBarViewModel"/>（表达式 / chips 选中态 / 计数 / 查找与清空命令），
/// 只影响显示（CH22）：表达式交给视图模型转给查询层重算包表，不丢包、不改序号。
/// </summary>
internal sealed class FilterBar : IDisposable
{
    private readonly FilterBarViewModel _vm;
    private readonly TextBox _exprBox;
    private readonly Border _clearButton;
    private readonly List<(Border Root, TextBlock Label, FilterBarViewModel.FilterChip Chip)> _chips = [];
    private readonly TextBlock _count;
    private readonly StackPanel _rightHost;
    private readonly BindingScope _scope = new();
    private bool _syncing;

    /// <summary>构造查询行。</summary>
    /// <param name="vm">查询行视图模型。</param>
    public FilterBar(FilterBarViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        _vm = vm;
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
            PlaceholderText = vm.Watermark,
            AcceptsReturn = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _exprBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _vm.ApplyCommand.Execute(null);
            }
        };
        _exprBox.TextChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            _vm.Expression = _exprBox.Text ?? string.Empty;
        };
        _clearButton = Ui.Clickable(
            Ui.Icon("x", 11, palette.Muted),
            () => _vm.ClearCommand.Execute(null),
            radius: 4,
            padding: new Thickness(4, 2, 4, 2));
        _clearButton.IsVisible = false;
        _clearButton.VerticalAlignment = VerticalAlignment.Center;

        var find = Ui.Clickable(
            Ui.Text("查找", 10.5, palette.AccentText, FontWeight.SemiBold),
            () => _vm.ApplyCommand.Execute(null),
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

        if (vm.Chips.Count > 0)
        {
            var chips = Ui.HStack(4);
            chips.VerticalAlignment = VerticalAlignment.Center;
            foreach (var chipVm in vm.Chips)
            {
                var labelBlock = Ui.Text(chipVm.Label, 10.5, palette.Muted);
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
                var captured = chipVm;
                chip.PointerEntered += (_, _) =>
                {
                    if (!captured.IsOn)
                    {
                        chip.Background = palette.Hover;
                    }
                };
                chip.PointerExited += (_, _) => ApplyChipStyle(chip, labelBlock, captured.IsOn);
                chip.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    captured.ToggleCommand.Execute(null);
                    e.Handled = true;
                };
                _chips.Add((chip, labelBlock, chipVm));
                _scope.Watch(chipVm, nameof(FilterBarViewModel.FilterChip.IsOn), () => ApplyChipStyle(chip, labelBlock, chipVm.IsOn));
                chips.Children.Add(chip);
            }

            // 快捷表达式横向可滚（窄窗口下不再被直接裁掉）：滚轮纵向滚动映射为横向滚动，并显示细滚动条
            var chipsScroll = new ScrollViewer
            {
                Content = chips,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Center,
                AllowAutoHide = false,
            };
            chipsScroll.PointerWheelChanged += (_, e) =>
            {
                if (Math.Abs(e.Delta.X) < 0.01 && Math.Abs(e.Delta.Y) < 0.01)
                {
                    return;
                }

                var max = Math.Max(0, chipsScroll.Extent.Width - chipsScroll.Viewport.Width);
                var delta = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.X : e.Delta.Y;
                chipsScroll.Offset = new Vector(Math.Clamp(chipsScroll.Offset.X - (delta * 48), 0, max), 0);
                e.Handled = true;
            };
            Grid.SetColumn(chipsScroll, 2);
            row.Children.Add(chipsScroll);
        }

        _count = Ui.Text(vm.CountText, 10.5, palette.Muted);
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

        _scope.Watch(vm, nameof(FilterBarViewModel.Expression), () =>
        {
            if (string.Equals(_exprBox.Text ?? string.Empty, vm.Expression, StringComparison.Ordinal))
            {
                return;
            }

            _syncing = true;
            try
            {
                _exprBox.Text = vm.Expression;
            }
            finally
            {
                _syncing = false;
            }
        });
        _scope.Watch(vm, nameof(FilterBarViewModel.HasExpression), () => _clearButton.IsVisible = vm.HasExpression);
        _scope.Watch(vm, nameof(FilterBarViewModel.CountText), () => _count.Text = vm.CountText);
    }

    /// <summary>查询行根控件。</summary>
    public Border Root { get; }

    /// <inheritdoc />
    public void Dispose() => _scope.Dispose();

    /// <summary>在查询行右侧追加控件（如「批量解码」/「工具」按钮）。</summary>
    /// <param name="control">附加控件。</param>
    public void AddRightExtra(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _rightHost.Children.Add(control);
    }

    private static void ApplyChipStyle(Border root, TextBlock label, bool on)
    {
        var palette = Ui.P;
        root.Background = on ? palette.AccentSoft : palette.Transparent;
        root.BorderBrush = on ? palette.Accent : palette.Border;
        label.Foreground = on ? palette.AccentText : palette.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }
}
