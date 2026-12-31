namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// 命令面板（原型 <c>renderCmdk</c> §29.14）：Ctrl+K 打开的浮层，统一入口跳转页面 / 打开面板 / 执行常用动作。
/// 纯视图：绑定 <see cref="CommandPaletteViewModel"/> 的 <see cref="CommandPaletteViewModel.IsOpen"/> / <see cref="CommandPaletteViewModel.Query"/> /
/// <see cref="CommandPaletteViewModel.Items"/> / <see cref="CommandPaletteViewModel.SelectedIndex"/>，并把 ↑↓ Enter Esc 转发给视图模型。
/// </summary>
internal sealed class CommandPalette : IDisposable
{
    private readonly CommandPaletteViewModel _vm;
    private readonly Border _panel;
    private readonly TextBox _query;
    private readonly StackPanel _list;
    private readonly TextBlock _count;
    private readonly BindingScope _scope = new();
    private bool _syncing;

    /// <summary>构造命令面板。</summary>
    /// <param name="vm">命令面板视图模型（命令目录 / 过滤排序 / 最近使用）。</param>
    public CommandPalette(CommandPaletteViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        _vm = vm;
        var palette = Ui.P;

        _query = new TextBox
        {
            FontSize = 13,
            Background = palette.Transparent,
            Foreground = palette.Text,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
            PlaceholderText = "搜索页面、面板或动作…（例如：进程 / 过滤 / 主题）",
            AcceptsReturn = false,
        };
        _query.TextChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            _vm.Query = _query.Text ?? string.Empty;
        };
        _query.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up or Key.Enter or Key.Escape)
            {
                HandleKey(e);
            }
        };

        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Height = 42,
            Margin = new Thickness(12, 0, 12, 0),
        };
        var headIcon = Ui.Icon("search", 15, palette.Muted);
        var esc = Kbd("Esc");
        Grid.SetColumn(headIcon, 0);
        Grid.SetColumn(_query, 1);
        Grid.SetColumn(esc, 2);
        head.Children.Add(headIcon);
        head.Children.Add(_query);
        head.Children.Add(esc);

        _list = new StackPanel { Spacing = 1, Margin = new Thickness(6, 4, 6, 4) };
        var scroll = new ScrollViewer
        {
            Content = _list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 320,
        };

        _count = Ui.Text(vm.CountText, 10, palette.Muted);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        var foot = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(12, 0, 12, 0),
            Height = 32,
        };
        var hints = Ui.HStack(10);
        hints.Children.Add(Ui.Text("↑↓ 选择 · Enter 执行 · Ctrl+K 开关", 10, palette.Muted));
        Grid.SetColumn(hints, 0);
        Grid.SetColumn(_count, 1);
        foot.Children.Add(hints);
        foot.Children.Add(_count);

        _panel = new Border
        {
            Width = 580,
            CornerRadius = new CornerRadius(10),
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 96, 0, 0),
            ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 28, OffsetY = 10, Color = Color.FromArgb(0x38, 0, 0, 0) }),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Children =
                {
                    head,
                    scroll,
                    foot,
                },
            },
        };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(foot, 2);
        var headRule = new Border { Height = 1, Background = palette.Divider, VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetRow(headRule, 0);
        ((Grid)_panel.Child!).Children.Add(headRule);
        var footRule = new Border { Height = 1, Background = palette.Divider, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetRow(footRule, 2);
        ((Grid)_panel.Child!).Children.Add(footRule);

        var mask = new Border { Background = palette.Overlay };
        mask.PointerPressed += (_, _) => _vm.CloseCommand.Execute(null);
        var host = new Grid();
        host.Children.Add(mask);
        host.Children.Add(_panel);
        Root = host;
        Root.IsVisible = vm.IsOpen;

        _scope.Watch(vm, nameof(CommandPaletteViewModel.IsOpen), () =>
        {
            Root.IsVisible = vm.IsOpen;
            if (vm.IsOpen)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (vm.IsOpen)
                    {
                        _query.Focus();
                    }
                }, DispatcherPriority.Input);
            }
        });
        _scope.Watch(vm, nameof(CommandPaletteViewModel.Query), () =>
        {
            if (string.Equals(_query.Text ?? string.Empty, vm.Query, StringComparison.Ordinal))
            {
                return;
            }

            _syncing = true;
            try
            {
                _query.Text = vm.Query;
            }
            finally
            {
                _syncing = false;
            }
        });
        _scope.Watch(vm, nameof(CommandPaletteViewModel.CountText), () => _count.Text = vm.CountText);
        _scope.Watch(vm, nameof(CommandPaletteViewModel.Items), RenderList);
        _scope.Watch(vm, nameof(CommandPaletteViewModel.SelectedIndex), RenderList);
    }

    /// <summary>浮层根控件（覆盖整个窗口；关闭时不可见）。</summary>
    public Grid Root { get; }

    /// <inheritdoc />
    public void Dispose() => _scope.Dispose();

    /// <summary>处理面板键盘事件（↑↓ 选择 / Enter 执行 / Esc 关闭）；返回是否已处理。</summary>
    /// <param name="e">键盘事件参数。</param>
    public bool HandleKey(KeyEventArgs e)
    {
        if (!_vm.IsOpen)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Escape:
                _vm.CloseCommand.Execute(null);
                e.Handled = true;
                return true;
            case Key.Down:
                _vm.MoveNextCommand.Execute(null);
                e.Handled = true;
                return true;
            case Key.Up:
                _vm.MovePreviousCommand.Execute(null);
                e.Handled = true;
                return true;
            case Key.Enter:
                _vm.ExecuteSelectedCommand.Execute(null);
                e.Handled = true;
                return true;
            default:
                return false;
        }
    }

    private void RenderList()
    {
        var palette = Ui.P;
        _list.Children.Clear();
        if (!_vm.HasItems)
        {
            var empty = new StackPanel { Spacing = 6, Margin = new Thickness(0, 22, 0, 22), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(Ui.Icon("search", 22, palette.Muted));
            var text = Ui.Text(_vm.EmptyText, 11.5, palette.Muted);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(text);
            _list.Children.Add(empty);
            return;
        }

        string? lastGroup = null;
        var items = _vm.Items;
        for (var i = 0; i < items.Count; i++)
        {
            var command = items[i];
            if (!string.Equals(command.Group, lastGroup, StringComparison.Ordinal))
            {
                lastGroup = command.Group;
                var cap = Ui.Text(command.Group, 10, palette.Muted, FontWeight.SemiBold);
                cap.Margin = new Thickness(8, 8, 8, 3);
                _list.Children.Add(cap);
            }

            var index = i;
            var on = i == _vm.SelectedIndex;
            var label = Ui.Text(command.Label, 12, on ? palette.AccentText : palette.Text, on ? FontWeight.SemiBold : FontWeight.Normal);
            var hint = Ui.Text(command.Hint, 10.5, palette.Muted, ellipsis: true);
            hint.Margin = new Thickness(8, 0, 0, 0);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 8 };
            var icon = Ui.Icon(command.Icon, 14, on ? palette.AccentText : palette.Text);
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(label, 1);
            Grid.SetColumn(hint, 2);
            row.Children.Add(icon);
            row.Children.Add(label);
            row.Children.Add(hint);
            var item = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 0, 8, 0),
                Background = on ? palette.AccentSoft : palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = row,
            };
            item.PointerEntered += (_, _) => _vm.Hover(index);
            item.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
                {
                    _vm.Execute(command);
                    e.Handled = true;
                }
            };
            _list.Children.Add(item);
        }
    }

    private static Border Kbd(string text)
    {
        var palette = Ui.P;
        return new Border
        {
            Height = 18,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(3),
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            Background = palette.SurfaceAlt,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text(text, 9.5, palette.Muted, mono: true),
        };
    }
}
