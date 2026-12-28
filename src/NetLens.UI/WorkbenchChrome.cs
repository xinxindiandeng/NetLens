namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>工作台视图条（原型 <c>.nic-views</c>：数据包 / 通信会话 / 统计分析 / 进程分析 等四视图切换 + 右侧计数）。</summary>
internal sealed class ViewBar
{
    private readonly List<(string Key, Border Root, TextBlock Label)> _tabs = [];
    private readonly TextBlock _right;
    private readonly StackPanel _rightHost;
    private readonly Action<string> _onSelect;
    private Control? _rightExtra;

    /// <summary>构造视图条。</summary>
    /// <param name="views">视图定义（键 + 标签）。</param>
    /// <param name="initial">初始激活视图键。</param>
    /// <param name="onSelect">切换回调。</param>
    public ViewBar(IReadOnlyList<(string Key, string Label)> views, string initial, Action<string> onSelect)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(onSelect);
        _onSelect = onSelect;
        var palette = Ui.P;
        var row = Ui.HStack(0);
        foreach (var (key, label) in views)
        {
            var text = Ui.Text(label, 11.5, palette.Muted);
            var tab = new Border
            {
                Height = 31,
                Padding = new Thickness(12, 0, 12, 0),
                BorderThickness = new Thickness(0, 0, 0, 2),
                BorderBrush = palette.Transparent,
                Background = palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = text,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var captured = key;
            tab.PointerEntered += (_, _) =>
            {
                if (ActiveKey != captured)
                {
                    text.Foreground = palette.Text;
                }
            };
            tab.PointerExited += (_, _) => ApplyTab(tab, text, captured);
            tab.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                if (ActiveKey != captured)
                {
                    ActiveKey = captured;
                    ApplyAll();
                    _onSelect(captured);
                }

                e.Handled = true;
            };
            _tabs.Add((key, tab, text));
            row.Children.Add(tab);
        }

        _right = Ui.Text(string.Empty, 10, palette.Muted);
        _right.VerticalAlignment = VerticalAlignment.Center;
        _right.Margin = new Thickness(0, 0, 8, 0);
        // 右侧承载区：计数文本 + 可选的附加控件（抓包页的流量趋势条）。
        _rightHost = Ui.HStack(8);
        _rightHost.VerticalAlignment = VerticalAlignment.Center;
        _rightHost.Children.Add(_right);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(row, 0);
        Grid.SetColumn(_rightHost, 1);
        grid.Children.Add(row);
        grid.Children.Add(_rightHost);
        Root = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 32,
            Child = grid,
        };
        ActiveKey = initial;
        ApplyAll();
    }

    /// <summary>视图条根控件。</summary>
    public Border Root { get; }

    /// <summary>当前激活视图键。</summary>
    public string ActiveKey { get; private set; }

    /// <summary>设置右侧计数说明。</summary>
    /// <param name="text">说明文本。</param>
    public void SetRight(string text) => _right.Text = text;

    /// <summary>在右侧计数文本旁附加自定义控件（如流量趋势条）；<c>null</c> 表示移除。</summary>
    /// <param name="control">附加控件。</param>
    public void SetRightExtra(Control? control)
    {
        if (_rightExtra is not null)
        {
            _rightHost.Children.Remove(_rightExtra);
            _rightExtra = null;
        }

        if (control is not null)
        {
            _rightExtra = control;
            _rightHost.Children.Add(control);
        }
    }

    /// <summary>程序化设置激活视图（不触发回调）。</summary>
    /// <param name="key">视图键。</param>
    public void SetActive(string key)
    {
        ActiveKey = key;
        ApplyAll();
    }

    /// <summary>按面板显隐收起/展开页签（§26.3 工作台面板框架）。</summary>
    /// <param name="key">视图键。</param>
    /// <param name="visible">是否可见。</param>
    public void SetVisible(string key, bool visible)
    {
        foreach (var (tabKey, root, _) in _tabs)
        {
            if (tabKey == key)
            {
                root.IsVisible = visible;
            }
        }
    }

    private void ApplyAll()
    {
        foreach (var (key, root, label) in _tabs)
        {
            ApplyTab(root, label, key);
        }
    }

    private void ApplyTab(Border root, TextBlock label, string key)
    {
        var palette = Ui.P;
        var on = key == ActiveKey;
        root.BorderBrush = on ? palette.Accent : palette.Transparent;
        label.Foreground = on ? palette.Text : palette.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }
}

/// <summary>工作台子标签条（原型 <c>.nic-subs</c>：分类 chips + 计数；计数为 0 时半透明）。</summary>
internal sealed class SubBar
{
    private readonly StackPanel _row;
    private readonly Action<string> _onSelect;
    private readonly List<(string Key, Border Root, TextBlock Label, TextBlock Count, bool Zero)> _chips = [];

    /// <summary>构造子标签条。</summary>
    /// <param name="onSelect">选择回调。</param>
    public SubBar(Action<string> onSelect)
    {
        ArgumentNullException.ThrowIfNull(onSelect);
        _onSelect = onSelect;
        var palette = Ui.P;
        _row = Ui.HStack(3);
        _row.Margin = new Thickness(6, 0, 6, 0);
        var scroll = new ScrollViewer
        {
            Content = _row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Height = 25,
        };
        Root = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = scroll,
        };
    }

    /// <summary>子标签条根控件。</summary>
    public Border Root { get; }

    /// <summary>当前激活子标签键。</summary>
    public string ActiveKey { get; private set; } = "all";

    /// <summary>重建子标签（切换视图时调用）。</summary>
    /// <param name="items">子标签（键 / 标签 / 计数；null 表示不显示计数）。</param>
    /// <param name="active">激活键。</param>
    public void SetItems(IReadOnlyList<(string Key, string Label, int? Count)> items, string active)
    {
        ArgumentNullException.ThrowIfNull(items);
        ActiveKey = active;
        var sameKeys = _chips.Count == items.Count;
        for (var i = 0; sameKeys && i < items.Count; i++)
        {
            sameKeys = _chips[i].Key == items[i].Key;
        }

        if (sameKeys)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var (_, _, label, count, _) = _chips[i];
                var item = items[i];
                count.Text = item.Count is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
                _chips[i] = (item.Key, _chips[i].Root, label, count, item.Count == 0);
            }

            ApplyAll();
            return;
        }

        _row.Children.Clear();
        _chips.Clear();
        var palette = Ui.P;
        foreach (var (key, label, count) in items)
        {
            var labelBlock = Ui.Text(label, 10.5, palette.Muted);
            var countBlock = Ui.Text(count is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty, 9.5, palette.Muted, mono: true);
            var content = Ui.HStack(4);
            content.Children.Add(labelBlock);
            content.Children.Add(countBlock);
            var root = new Border
            {
                Height = 19,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(999),
                Background = palette.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = content,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var captured = key;
            root.PointerEntered += (_, _) =>
            {
                if (ActiveKey != captured)
                {
                    root.Background = palette.Hover;
                }
            };
            root.PointerExited += (_, _) => ApplyChip(root, labelBlock, countBlock, captured, count == 0);
            root.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                if (ActiveKey != captured)
                {
                    ActiveKey = captured;
                    ApplyAll();
                    _onSelect(captured);
                }

                e.Handled = true;
            };
            _chips.Add((key, root, labelBlock, countBlock, count == 0));
            _row.Children.Add(root);
        }

        ApplyAll();
    }

    private void ApplyAll()
    {
        foreach (var (key, root, label, count, zero) in _chips)
        {
            ApplyChip(root, label, count, key, zero);
        }
    }

    private void ApplyChip(Border root, TextBlock label, TextBlock countBlock, string key, bool zero)
    {
        var palette = Ui.P;
        var on = key == ActiveKey;
        root.Background = on ? palette.AccentSoft : palette.Transparent;
        root.Opacity = zero && !on ? 0.55 : 1.0;
        label.Foreground = on ? palette.AccentText : palette.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        countBlock.Foreground = on ? palette.AccentText : palette.Muted;
    }
}
