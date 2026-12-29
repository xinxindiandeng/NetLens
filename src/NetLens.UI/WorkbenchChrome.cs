namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// 左侧分组导航卡片（原型 <c>.et-nav</c>，136px 圆角卡片）：按分组列出视图分类条目 + 计数；
/// 当前条目高亮（主色浅底 + 主色文字 + 半粗），计数为 0 时半透明。
/// 纯视图：条目定义、当前项与计数全部来自工作台视图模型（经 <see cref="SetActive"/> / <see cref="SetCounts"/> / <see cref="SetViewVisible"/> 写入）。
/// </summary>
internal sealed class GroupNav
{
    private readonly List<(NavItem Item, Border Root, TextBlock Label, TextBlock Count)> _items = [];
    private readonly Action<string, string> _onSelect;
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private string _activeKey = string.Empty;

    /// <summary>构造分组导航。</summary>
    /// <param name="groups">分组定义（来自工作台视图模型的 <c>Navigation</c>）。</param>
    /// <param name="onSelect">选择回调（视图键、分类键），由页面转发给视图模型。</param>
    public GroupNav(IReadOnlyList<NavGroup> groups, Action<string, string> onSelect)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(onSelect);
        _onSelect = onSelect;
        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 1 };
        stack.Margin = new Thickness(6, 8, 6, 8);
        foreach (var group in groups)
        {
            var cap = Ui.Text(group.Title, 10, palette.Muted, FontWeight.SemiBold);
            cap.Margin = new Thickness(8, 8, 8, 4);
            stack.Children.Add(cap);
            foreach (var item in group.Items)
            {
                var label = Ui.Text(item.Label, 11.5, palette.Text, ellipsis: true);
                var count = Ui.Text(string.Empty, 10, palette.Muted, mono: true);
                count.HorizontalAlignment = HorizontalAlignment.Right;
                count.Margin = new Thickness(4, 0, 4, 0);
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                Grid.SetColumn(label, 0);
                Grid.SetColumn(count, 1);
                grid.Children.Add(label);
                grid.Children.Add(count);
                var root = new Border
                {
                    Height = 26,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 0, 4, 0),
                    Background = palette.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Child = grid,
                };
                var captured = item;
                root.PointerEntered += (_, _) =>
                {
                    if (_activeKey != captured.Key)
                    {
                        root.Background = palette.Hover;
                    }
                };
                root.PointerExited += (_, _) =>
                {
                    if (_activeKey != captured.Key)
                    {
                        root.Background = palette.Transparent;
                    }
                };
                root.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    if (_activeKey != captured.Key)
                    {
                        _onSelect(captured.View, captured.Tab);
                    }

                    e.Handled = true;
                };
                ToolTip.SetTip(root, item.Label);
                _items.Add((item, root, label, count));
                stack.Children.Add(root);
            }
        }

        Root = new Border
        {
            Width = 136,
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = new ScrollViewer
            {
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        };
        ApplyAll();
    }

    /// <summary>导航卡片根控件。</summary>
    public Border Root { get; }

    /// <summary>更新各条目计数（键为 <see cref="NavItem.Key"/>；缺省不显示计数）。</summary>
    /// <param name="counts">计数表；<c>null</c> 表示清空计数。</param>
    public void SetCounts(IReadOnlyDictionary<string, int>? counts)
    {
        _counts.Clear();
        if (counts is not null)
        {
            foreach (var (key, value) in counts)
            {
                _counts[key] = value;
            }
        }

        ApplyAll();
    }

    /// <summary>按面板显隐收起 / 展开某视图的全部条目（配置中心面板开关，§26.3）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="visible">是否可见。</param>
    public void SetViewVisible(string view, bool visible)
    {
        foreach (var (item, root, _, _) in _items)
        {
            if (string.Equals(item.View, view, StringComparison.Ordinal))
            {
                root.IsVisible = visible;
            }
        }
    }

    /// <summary>按视图模型当前视图与分类高亮对应条目（不触发回调）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="tab">分类键。</param>
    public void SetActive(string view, string tab)
    {
        var key = $"{view}:{tab}";
        if (string.Equals(_activeKey, key, StringComparison.Ordinal))
        {
            return;
        }

        _activeKey = key;
        ApplyAll();
    }

    private void ApplyAll()
    {
        var palette = Ui.P;
        foreach (var (item, root, label, count) in _items)
        {
            var on = item.Key == _activeKey;
            var hasCount = _counts.TryGetValue(item.Key, out var n);
            count.Text = hasCount ? n.ToString(CultureInfo.InvariantCulture) : string.Empty;
            root.Background = on ? palette.AccentSoft : palette.Transparent;
            root.Opacity = hasCount && n == 0 && !on ? 0.55 : 1.0;
            label.Foreground = on ? palette.AccentText : palette.Text;
            label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            count.Foreground = on ? palette.AccentText : palette.Muted;
        }
    }
}

/// <summary>
/// 分页脚（原型 <c>.et-foot .et-pager</c>）：共 N 条 · 第 x / y 页 + 上一页 / 页码 / 下一页。
/// 纯视图：绑定 <see cref="PagerViewModel"/> 的 <see cref="PagerViewModel.Summary"/> 与 <see cref="PagerViewModel.Buttons"/>，
/// 点击页码转发为 <see cref="PagerViewModel.MoveTo"/>。
/// </summary>
internal sealed class PagerBar : IDisposable
{
    private readonly PagerViewModel _vm;
    private readonly TextBlock _total;
    private readonly StackPanel _pages;
    private readonly BindingScope _scope = new();

    /// <summary>构造分页脚。</summary>
    /// <param name="vm">分页脚视图模型。</param>
    public PagerBar(PagerViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        _vm = vm;
        var palette = Ui.P;
        _total = Ui.Text(vm.Summary, 10.5, palette.Muted);
        _pages = Ui.HStack(3);
        _pages.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.HStack(8);
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_total);
        row.Children.Add(_pages);
        Root = row;

        _scope.Watch(vm, nameof(PagerViewModel.Summary), () => _total.Text = vm.Summary);
        _scope.Watch(vm, nameof(PagerViewModel.Buttons), RenderButtons);
    }

    /// <summary>分页脚根控件。</summary>
    public StackPanel Root { get; }

    /// <inheritdoc />
    public void Dispose() => _scope.Dispose();

    private void RenderButtons()
    {
        _pages.Children.Clear();
        foreach (var item in _vm.Buttons)
        {
            _pages.Children.Add(item.IsEllipsis ? Ui.Text(item.Text, 10, Ui.P.Muted) : PageButton(item));
        }
    }

    private Border PageButton(PageButtonItem item)
    {
        var palette = Ui.P;
        var enabled = item.Enabled && !item.Active;
        var button = new Border
        {
            MinWidth = 22,
            Height = 22,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(4),
            Background = item.Active ? palette.AccentSoft : palette.Transparent,
            BorderBrush = item.Active ? palette.Accent : palette.Border,
            BorderThickness = new Thickness(1),
            Cursor = enabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Opacity = item.Enabled ? 1 : 0.4,
            Child = Ui.Text(item.Text, 10, item.Active ? palette.AccentText : palette.Muted, item.Active ? FontWeight.SemiBold : FontWeight.Normal, mono: true),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (enabled)
        {
            button.PointerEntered += (_, _) => button.Background = palette.Hover;
            button.PointerExited += (_, _) => button.Background = palette.Transparent;
            button.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                _vm.MoveTo(item.Page);
                e.Handled = true;
            };
        }

        return button;
    }
}
