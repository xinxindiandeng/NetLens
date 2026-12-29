namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>分组导航条目（原型 <c>NIC_NAV</c> / <c>TXN_NAV</c> 的 <c>et-item</c>）。</summary>
/// <param name="View">视图键（packet / flow / stats / process / req / group / block）。</param>
/// <param name="Tab">分类键。</param>
/// <param name="Label">显示标签。</param>
internal sealed record NavItem(string View, string Tab, string Label)
{
    /// <summary>唯一键（视图 + 分类）。</summary>
    public string Key => $"{View}:{Tab}";
}

/// <summary>分组导航分组（原型 <c>et-group</c>：组标题 + 条目列表）。</summary>
/// <param name="Title">分组标题。</param>
/// <param name="Items">条目列表。</param>
internal sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

/// <summary>
/// 左侧分组导航卡片（原型 <c>.et-nav</c>，136px 圆角卡片）：按分组列出视图分类条目 + 计数；
/// 当前条目高亮（主色浅底 + 主色文字 + 半粗），计数为 0 时半透明。
/// </summary>
internal sealed class GroupNav
{
    private readonly List<(NavItem Item, Border Root, TextBlock Label, TextBlock Count)> _items = [];
    private readonly Action<string, string> _onSelect;
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private string _activeKey = string.Empty;

    /// <summary>构造分组导航。</summary>
    /// <param name="groups">分组定义。</param>
    /// <param name="initialView">初始视图键。</param>
    /// <param name="initialTab">初始分类键。</param>
    /// <param name="onSelect">选择回调（视图键、分类键）。</param>
    public GroupNav(IReadOnlyList<NavGroup> groups, string initialView, string initialTab, Action<string, string> onSelect)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(onSelect);
        _onSelect = onSelect;
        _activeKey = $"{initialView}:{initialTab}";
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
                        _activeKey = captured.Key;
                        ApplyAll();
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

    /// <summary>程序化设置当前条目（不触发回调）。</summary>
    /// <param name="view">视图键。</param>
    /// <param name="tab">分类键。</param>
    public void SetActive(string view, string tab)
    {
        _activeKey = $"{view}:{tab}";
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
/// 页码只保留 1、当前页 ±1 与末页，中间用省略号占位。
/// </summary>
internal sealed class PagerBar
{
    private readonly TextBlock _total;
    private readonly StackPanel _pages;
    private readonly Action<int> _onPage;
    private int _totalCount;
    private int _page = 1;
    private int _pageSize = 200;

    /// <summary>构造分页脚。</summary>
    /// <param name="onPage">翻页回调（目标页码，从 1 开始）。</param>
    public PagerBar(Action<int> onPage)
    {
        ArgumentNullException.ThrowIfNull(onPage);
        _onPage = onPage;
        var palette = Ui.P;
        _total = Ui.Text("共 0 条", 10.5, palette.Muted);
        _pages = Ui.HStack(3);
        _pages.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.HStack(8);
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_total);
        row.Children.Add(_pages);
        Root = row;
    }

    /// <summary>分页脚根控件。</summary>
    public StackPanel Root { get; }

    /// <summary>总条数。</summary>
    public int Total => _totalCount;

    /// <summary>每页条数。</summary>
    public int PageSize => _pageSize;

    /// <summary>当前页码（从 1 开始）。</summary>
    public int Page => _page;

    /// <summary>设置总条数并重绘页码；当前页越界时回落到末页。</summary>
    /// <param name="total">总条数。</param>
    /// <param name="pageSize">每页条数。</param>
    public void SetTotal(int total, int pageSize = 200)
    {
        _totalCount = Math.Max(0, total);
        _pageSize = Math.Max(1, pageSize);
        var pages = PageCount;
        if (_page > pages)
        {
            _page = pages;
        }

        if (_page < 1)
        {
            _page = 1;
        }

        var palette = Ui.P;
        _total.Text = $"共 {_totalCount.ToString(CultureInfo.InvariantCulture)} 条 · 第 {_page.ToString(CultureInfo.InvariantCulture)} / {pages.ToString(CultureInfo.InvariantCulture)} 页";
        _pages.Children.Clear();
        _pages.Children.Add(PageButton("‹", Math.Max(1, _page - 1), _page > 1));
        var numbers = new SortedSet<int> { 1, pages };
        for (var n = _page - 1; n <= _page + 1; n++)
        {
            if (n >= 1 && n <= pages)
            {
                numbers.Add(n);
            }
        }

        var previous = 0;
        foreach (var n in numbers)
        {
            if (previous != 0 && n - previous > 1)
            {
                _pages.Children.Add(Ui.Text("…", 10, palette.Muted));
            }

            _pages.Children.Add(PageButton(n.ToString(CultureInfo.InvariantCulture), n, enabled: true, active: n == _page));
            previous = n;
        }

        _pages.Children.Add(PageButton("›", Math.Min(pages, _page + 1), _page < pages));
    }

    /// <summary>当前页的条目切片范围（起、止索引，止为开区间）。</summary>
    /// <param name="count">当前集合条数。</param>
    public (int Start, int End) Slice(int count)
    {
        if (count <= 0)
        {
            return (0, 0);
        }

        var start = Math.Min((_page - 1) * _pageSize, count);
        var end = Math.Min(start + _pageSize, count);
        return (start, end);
    }

    private int PageCount => Math.Max(1, (_totalCount + _pageSize - 1) / _pageSize);

    private Border PageButton(string label, int page, bool enabled, bool active = false)
    {
        var palette = Ui.P;
        var button = new Border
        {
            MinWidth = 22,
            Height = 22,
            Padding = new Thickness(5, 0, 5, 0),
            CornerRadius = new CornerRadius(4),
            Background = active ? palette.AccentSoft : palette.Transparent,
            BorderBrush = active ? palette.Accent : palette.Border,
            BorderThickness = new Thickness(1),
            Cursor = enabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Opacity = enabled ? 1 : 0.4,
            Child = Ui.Text(label, 10, active ? palette.AccentText : palette.Muted, active ? FontWeight.SemiBold : FontWeight.Normal, mono: true),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (enabled && !active)
        {
            button.PointerEntered += (_, _) => button.Background = palette.Hover;
            button.PointerExited += (_, _) => button.Background = palette.Transparent;
        }

        button.PointerPressed += (_, e) =>
        {
            if (!enabled || active || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _page = page;
            _onPage(page);
            e.Handled = true;
        };
        return button;
    }
}
