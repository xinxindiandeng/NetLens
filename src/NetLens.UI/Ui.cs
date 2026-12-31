namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using NetLens.UI.Services;
using IcoPath = Avalonia.Controls.Shapes.Path;

/// <summary>表格列定义：表头、列宽（像素或星号）、单元格工厂与对齐方式。</summary>
/// <typeparam name="T">行类型。</typeparam>
/// <param name="Header">表头文本。</param>
/// <param name="Width">列宽。</param>
/// <param name="Cell">单元格内容工厂。</param>
/// <param name="Right">是否右对齐（数值列）。</param>
/// <param name="SortKey">排序键（null = 该列不支持点击排序；见 F201「UI 列头排序仅视图」）。</param>
internal sealed record UiColumn<T>(string Header, GridLength Width, Func<T, Control> Cell, bool Right = false, string? SortKey = null);

/// <summary>
/// 桌面端视图基元（纯视图层，无业务逻辑）：颜色全部取自 <see cref="UiTheme.Palette"/>，
/// 图标路径沿用原型 <c>docs/ui-prototype/js/core/ui-kit.js</c> 的 16×16 SVG 定义。
/// </summary>
internal static class Ui
{
    private static readonly (string Path, bool Filled)[] PulseIcon = [("M1.5 8 H5 L6.4 4.2 L9 11.8 L10.4 8 H14.5", false)];
    private static readonly (string Path, bool Filled)[] AppsIcon = [("M2 2 H7 V7 H2 Z M9 2 H14 V7 H9 Z M2 9 H7 V14 H2 Z M9 9 H14 V14 H9 Z", false)];
    private static readonly (string Path, bool Filled)[] DiagIcon = [("M2.2 13 V9.2 M6 13 V5.4 M9.8 13 V7.2 M13.6 13 V3.2", false)];
    private static readonly (string Path, bool Filled)[] ClockIcon = [("M8 2.4 A5.6 5.6 0 1 0 8 13.6 A5.6 5.6 0 1 0 8 2.4 Z M8 5 V8.2 L10.1 9.5", false)];
    private static readonly (string Path, bool Filled)[] SlidersIcon = [("M2 5 H8.8 M12 5 H14 M2 11 H3.9 M7.1 11 H14 M10.4 3.4 A1.6 1.6 0 1 0 10.4 6.6 A1.6 1.6 0 1 0 10.4 3.4 Z M5.5 9.4 A1.6 1.6 0 1 0 5.5 12.6 A1.6 1.6 0 1 0 5.5 9.4 Z", false)];
    private static readonly (string Path, bool Filled)[] CubeIcon = [("M8 1.8 L13 4.6 V11.2 L8 14 L3 11.2 V4.6 Z M3 4.6 L8 7.4 L13 4.6 M8 7.4 V14", false)];
    private static readonly (string Path, bool Filled)[] GearIcon = [("M8 5.9 A2.1 2.1 0 1 0 8 10.1 A2.1 2.1 0 1 0 8 5.9 Z M8 1.8 V3.5 M8 12.5 V14.2 M1.8 8 H3.5 M12.5 8 H14.2 M3.6 3.6 L4.8 4.8 M11.2 11.2 L12.4 12.4 M12.4 3.6 L11.2 4.8 M4.8 11.2 L3.6 12.4", false)];
    private static readonly (string Path, bool Filled)[] SearchIcon = [("M7 2.7 A4.3 4.3 0 1 0 7 11.3 A4.3 4.3 0 1 0 7 2.7 Z M10.2 10.2 L14 14", false)];
    private static readonly (string Path, bool Filled)[] PlusIcon = [("M8 3.2 V12.8 M3.2 8 H12.8", false)];
    private static readonly (string Path, bool Filled)[] XIcon = [("M3.6 3.6 L12.4 12.4 M12.4 3.6 L3.6 12.4", false)];
    private static readonly (string Path, bool Filled)[] CheckIcon = [("M3.2 8.4 L6.3 11.5 L12.8 4.7", false)];
    private static readonly (string Path, bool Filled)[] PlayIcon = [("M5 3.4 L12.6 8 L5 12.6 Z", true)];
    private static readonly (string Path, bool Filled)[] StopIcon = [("M4 4 H12 V12 H4 Z", true)];
    private static readonly (string Path, bool Filled)[] MoreIcon = [("M3.4 6.85 A1.15 1.15 0 1 0 3.4 9.15 A1.15 1.15 0 1 0 3.4 6.85 Z M8 6.85 A1.15 1.15 0 1 0 8 9.15 A1.15 1.15 0 1 0 8 6.85 Z M12.6 6.85 A1.15 1.15 0 1 0 12.6 9.15 A1.15 1.15 0 1 0 12.6 6.85 Z", true)];
    private static readonly (string Path, bool Filled)[] ChevronIcon = [("M6 3.6 L10.4 8 L6 12.4", false)];
    private static readonly (string Path, bool Filled)[] MenuIcon = [("M2.5 4 H13.5 M2.5 8 H13.5 M2.5 12 H13.5", false)];
    private static readonly (string Path, bool Filled)[] ShareIcon = [("M8 10.5 V2.2 M5 5.2 L8 2.2 L11 5.2 M3 9.2 V12.8 H13 V9.2", false)];
    private static readonly (string Path, bool Filled)[] SendIcon = [("M2 8 L13 3 L9.8 14 L7 10.2 Z M7 10.2 L13 3", false)];
    private static readonly (string Path, bool Filled)[] PanelIcon = [("M2.4 2.8 H13.6 V13.2 H2.4 Z M9.6 2.8 V13.2", false)];
    private static readonly (string Path, bool Filled)[] RefreshIcon = [("M12.8 8 A4.8 4.8 0 1 1 11.4 4.5 M11.6 2.1 V4.9 H8.8", false)];
    private static readonly (string Path, bool Filled)[] SunIcon = [("M8 5.4 A2.6 2.6 0 1 0 8 10.6 A2.6 2.6 0 1 0 8 5.4 Z M8 1.8 V3.1 M8 12.9 V14.2 M1.8 8 H3.1 M12.9 8 H14.2 M3.6 3.6 L4.5 4.5 M11.5 11.5 L12.4 12.4 M12.4 3.6 L11.5 4.5 M4.5 11.5 L3.6 12.4", false)];
    private static readonly (string Path, bool Filled)[] MoonIcon = [("M12.9 9.6 A5.2 5.2 0 0 1 6.4 3.1 A5.4 5.4 0 1 0 12.9 9.6 Z", false)];
    private static readonly (string Path, bool Filled)[] MonitorIcon = [("M2.2 3 H13.8 V10.6 H2.2 Z M5.4 13.2 H10.6 M8 10.6 V13.2", false)];
    private static readonly (string Path, bool Filled)[] CopyIcon = [("M5.6 5.6 H12.8 V13 H5.6 Z M3.2 10.4 V3 H10.4 V5.6", false)];
    private static readonly (string Path, bool Filled)[] ExpandAllIcon = [("M3.4 3.6 L8 7.6 L12.6 3.6 M3.4 8.4 L8 12.4 L12.6 8.4", false)];
    private static readonly (string Path, bool Filled)[] CollapseAllIcon = [("M3.4 12.4 L8 8.4 L12.6 12.4 M3.4 7.6 L8 3.6 L12.6 7.6", false)];

    private static readonly Dictionary<string, (string Path, bool Filled)[]> Icons = new(StringComparer.Ordinal)
    {
        ["pulse"] = PulseIcon,
        ["apps"] = AppsIcon,
        ["diag"] = DiagIcon,
        ["clock"] = ClockIcon,
        ["sliders"] = SlidersIcon,
        ["cube"] = CubeIcon,
        ["gear"] = GearIcon,
        ["search"] = SearchIcon,
        ["plus"] = PlusIcon,
        ["x"] = XIcon,
        ["check"] = CheckIcon,
        ["play"] = PlayIcon,
        ["stop"] = StopIcon,
        ["more"] = MoreIcon,
        ["chevron"] = ChevronIcon,
        ["menu"] = MenuIcon,
        ["share"] = ShareIcon,
        ["send"] = SendIcon,
        ["panel"] = PanelIcon,
        ["refresh"] = RefreshIcon,
        ["sun"] = SunIcon,
        ["moon"] = MoonIcon,
        ["monitor"] = MonitorIcon,
        ["copy"] = CopyIcon,
        ["expand"] = ExpandAllIcon,
        ["collapse"] = CollapseAllIcon,
    };

    /// <summary>当前调色板。</summary>
    public static UiPalette P => UiTheme.Palette;

    /// <summary>等宽字体（Cascadia Mono / Consolas）。</summary>
    public static FontFamily MonoFont { get; } = new("Cascadia Mono, Consolas, Microsoft YaHei");

    /// <summary>构建矢量图标（16×16 坐标系按尺寸缩放）。</summary>
    /// <param name="name">图标名（与原型 <c>ICONS</c> 对齐）。</param>
    /// <param name="size">边长（dp）。</param>
    /// <param name="color">描边/填充色，缺省用正文色。</param>
    public static Control Icon(string name, double size = 14, IBrush? color = null)
    {
        var brush = color ?? P.Text;
        var canvas = new Canvas { Width = 16, Height = 16 };
        if (Icons.TryGetValue(name, out var defs))
        {
            foreach (var (data, filled) in defs)
            {
                canvas.Children.Add(new IcoPath
                {
                    Data = Geometry.Parse(data),
                    Stroke = filled ? null : brush,
                    StrokeThickness = 1.5,
                    Fill = filled ? brush : null,
                });
            }
        }

        return new Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform };
    }

    /// <summary>构建文本块。</summary>
    /// <param name="text">文本。</param>
    /// <param name="size">字号（缺省 12）。</param>
    /// <param name="fg">前景色（缺省正文色）。</param>
    /// <param name="weight">字重。</param>
    /// <param name="mono">是否等宽字体。</param>
    /// <param name="ellipsis">是否超长省略。</param>
    public static TextBlock Text(string text, double size = 12, IBrush? fg = null, FontWeight? weight = null, bool mono = false, bool ellipsis = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = fg ?? P.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (weight is { } w)
        {
            block.FontWeight = w;
        }

        if (mono)
        {
            block.FontFamily = MonoFont;
        }

        if (ellipsis)
        {
            block.TextTrimming = TextTrimming.CharacterEllipsis;
        }

        return block;
    }

    /// <summary>构建圆角标签（徽标）。</summary>
    /// <param name="text">标签文本。</param>
    /// <param name="bg">底色。</param>
    /// <param name="fg">前景色。</param>
    /// <param name="fontSize">字号（缺省 10）。</param>
    /// <param name="height">高度（缺省 18）。</param>
    /// <param name="radius">圆角（缺省 999 胶囊）。</param>
    public static Border Tag(string text, IBrush bg, IBrush fg, double fontSize = 10, double height = 18, double radius = 999)
    {
        return new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(radius),
            Height = height,
            Padding = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = FontWeight.SemiBold,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>构建可点击容器：自带指针手型、悬停底色与左键回调（替代主题按钮，保证原型观感一致）。</summary>
    /// <param name="content">内容控件。</param>
    /// <param name="onClick">左键点击动作。</param>
    /// <param name="bg">常态底色（缺省透明）。</param>
    /// <param name="hover">悬停底色（缺省中性叠加）。</param>
    /// <param name="border">描边色（缺省无描边）。</param>
    /// <param name="radius">圆角（缺省 4）。</param>
    /// <param name="padding">内边距。</param>
    /// <param name="enabled">是否可点击；禁用时半透明且不响应。</param>
    public static Border Clickable(
        Control content,
        Action onClick,
        IBrush? bg = null,
        IBrush? hover = null,
        IBrush? border = null,
        double radius = 4,
        Thickness? padding = null,
        bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(onClick);
        var palette = P;
        var normal = bg ?? palette.Transparent;
        var hoverBg = hover ?? palette.Hover;
        var borderControl = new Border
        {
            Child = content,
            Background = normal,
            BorderBrush = border,
            BorderThickness = border is null ? default : new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = padding ?? default,
            Cursor = enabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Opacity = enabled ? 1 : 0.45,
        };
        if (!enabled)
        {
            return borderControl;
        }

        borderControl.PointerEntered += (_, _) => borderControl.Background = hoverBg;
        borderControl.PointerExited += (_, _) => borderControl.Background = normal;
        borderControl.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(borderControl).Properties.IsLeftButtonPressed)
            {
                return;
            }

            onClick();
            e.Handled = true;
        };
        return borderControl;
    }

    /// <summary>构建带圆角的卡片容器。</summary>
    /// <param name="child">内容。</param>
    /// <param name="padding">内边距（缺省 12）。</param>
    /// <param name="bg">底色（缺省卡片表面）。</param>
    /// <param name="border">描边（缺省分隔描边）。</param>
    /// <param name="radius">圆角（缺省 8）。</param>
    public static Border Card(Control child, Thickness? padding = null, IBrush? bg = null, IBrush? border = null, double radius = 8)
    {
        return new Border
        {
            Child = child,
            Padding = padding ?? new Thickness(12),
            Background = bg ?? P.Surface,
            BorderBrush = border ?? P.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            ClipToBounds = true,
        };
    }

    /// <summary>构建横向/纵向分隔线。</summary>
    /// <param name="vertical">true 为竖线，false 为横线。</param>
    public static Border Separator(bool vertical = false)
    {
        return new Border
        {
            Background = P.Divider,
            Width = vertical ? 1 : double.NaN,
            Height = vertical ? double.NaN : 1,
            Margin = vertical ? new Thickness(4, 0) : new Thickness(0, 6),
        };
    }

    /// <summary>构建带占位符的输入框（统一样式，供对话框与面板使用）。</summary>
    /// <param name="text">初始文本。</param>
    /// <param name="watermark">占位符。</param>
    /// <param name="mono">是否等宽字体。</param>
    /// <param name="height">高度（缺省 26）。</param>
    /// <param name="multiline">是否多行文本框。</param>
    public static TextBox Input(string? text = null, string? watermark = null, bool mono = false, double height = 26, bool multiline = false)
    {
        var palette = P;
        var box = new TextBox
        {
            Text = text ?? string.Empty,
            PlaceholderText = watermark,
            Height = height,
            MinHeight = 0,
            FontSize = 11,
            Padding = new Thickness(6, 3, 6, 3),
            Background = palette.Surface,
            Foreground = palette.Text,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        if (mono)
        {
            box.FontFamily = MonoFont;
        }

        return box;
    }

    /// <summary>构建多行文本域（等宽字体、自动换行、统一样式）。</summary>
    /// <param name="watermark">占位符。</param>
    /// <param name="readOnly">是否只读。</param>
    /// <param name="wrap">是否自动换行（缺省 true）。</param>
    public static TextBox TextArea(string? watermark = null, bool readOnly = false, bool wrap = true)
    {
        var palette = P;
        var box = new TextBox
        {
            PlaceholderText = watermark,
            IsReadOnly = readOnly,
            MinHeight = 90,
            FontSize = 11,
            FontFamily = MonoFont,
            Padding = new Thickness(8, 6, 8, 6),
            Background = readOnly ? palette.SurfaceAlt : palette.Surface,
            Foreground = palette.Text,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            AcceptsReturn = true,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        return box;
    }

    /// <summary>
    /// 构建统一表格：固定表头 + 可选中的行列表 + 空态覆盖层。
    /// 行模板按列定义生成，列表虚拟化与滚动由 <see cref="ListBox"/> 负责；
    /// <paramref name="items"/> 变化时表格自动更新（无需重建控件）。
    /// </summary>
    /// <typeparam name="T">行类型。</typeparam>
    /// <param name="columns">列定义。</param>
    /// <param name="items">行集合（由视图模型维护）。</param>
    /// <param name="onSelect">选中行回调。</param>
    /// <param name="emptyText">空态标题。</param>
    /// <param name="emptyHint">空态说明（可空）。</param>
    /// <param name="rowHeight">行高（缺省 30）。</param>
    /// <param name="hint">表格底部说明（可空）。</param>
    /// <param name="contextMenu">行右键菜单请求（可空；右键行时先选中该行再回调，参数为行与锚点控件）。</param>
    /// <param name="onSort">列头排序回调（可空；非空时带 <see cref="UiColumn{T}.SortKey"/> 的列头可点击，回调参数为当前排序键与是否降序，空键表示取消排序）。</param>
    /// <param name="sortKey">初始排序列键（缺省无排序）。</param>
    /// <param name="sortDesc">初始是否降序。</param>
    /// <param name="onListReady">表格构建完成后的定位回调（传入「选中并滚动到指定行」委托；可空，供页内跳转高亮用）。</param>
    public static Control TableList<T>(
        IReadOnlyList<UiColumn<T>> columns,
        ObservableCollection<T> items,
        Action<T>? onSelect,
        string emptyText,
        string? emptyHint = null,
        double rowHeight = 30,
        string? hint = null,
        Func<T, Control, Task>? contextMenu = null,
        Action<string, bool>? onSort = null,
        string? sortKey = null,
        bool sortDesc = false,
        Action<Action<T>>? onListReady = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(items);
        var palette = P;
        var defs = BuildColumns(columns);

        // F201「UI 列头排序仅视图」：点击表头只改变视图排序（升序 → 降序 → 取消），不改数据与序号。
        var activeSortKey = sortKey ?? string.Empty;
        var activeSortDesc = sortDesc;
        var headerCells = new List<(Border Cell, TextBlock Text, UiColumn<T> Column)>(columns.Count);
        var header = new Grid { ColumnDefinitions = defs, Height = 28, Background = palette.SurfaceAlt };
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var text = new TextBlock
            {
                Text = col.Header,
                FontSize = 10.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = palette.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = col.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            var headerCell = new Border
            {
                Padding = new Thickness(6, 0, 6, 0),
                Child = text,
                Background = palette.Transparent,
            };
            if (onSort is not null && col.SortKey is not null)
            {
                var sortable = col;
                headerCell.Cursor = new Cursor(StandardCursorType.Hand);
                headerCell.PointerEntered += (_, _) => headerCell.Background = palette.Hover;
                headerCell.PointerExited += (_, _) => headerCell.Background = palette.Transparent;
                headerCell.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(headerCell).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    ApplySortClick(sortable.SortKey!);
                    e.Handled = true;
                };

                ToolTip.SetTip(headerCell, $"按「{col.Header}」排序（点击切换升序 / 降序 / 取消）");
            }

            Grid.SetColumn(headerCell, i);
            header.Children.Add(headerCell);
            headerCells.Add((headerCell, text, col));
        }

        void RenderHeader()
        {
            foreach (var (_, text, col) in headerCells)
            {
                var isSortable = onSort is not null && col.SortKey is not null;
                var active = isSortable && activeSortKey.Length > 0 && string.Equals(activeSortKey, col.SortKey, StringComparison.Ordinal);
                text.Text = active ? col.Header + (activeSortDesc ? " ▼" : " ▲") : col.Header;
                text.Foreground = active ? palette.Text : palette.Muted;
            }
        }

        void ApplySortClick(string key)
        {
            if (string.Equals(activeSortKey, key, StringComparison.Ordinal))
            {
                if (activeSortDesc)
                {
                    // 第三次点击同一列：取消排序，回到默认序号序。
                    activeSortKey = string.Empty;
                    activeSortDesc = false;
                }
                else
                {
                    activeSortDesc = true;
                }
            }
            else
            {
                activeSortKey = key;
                activeSortDesc = false;
            }

            RenderHeader();
            onSort?.Invoke(activeSortKey, activeSortDesc);
        }

        RenderHeader();

        var list = new ListBox
        {
            ItemsSource = items,
            Background = palette.Surface,
            BorderThickness = default,
            Padding = default,
            ItemTemplate = new FuncDataTemplate<T>((item, _) => BuildRow(item, columns, rowHeight)),
        };
        // 列宽已全部按权重自适应；当窗口/卡片窄到列内容的最小宽度仍放不下时，退化为可横向滚动，避免直接裁掉尾列
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        list.Resources["ListBoxItemBackground"] = palette.Transparent;
        list.Resources["ListBoxItemBackgroundPointerOver"] = palette.Hover;
        list.Resources["ListBoxItemBackgroundSelected"] = palette.Selected;
        list.Resources["ListBoxItemBackgroundSelectedPointerOver"] = palette.Selected;
        list.Resources["ListBoxItemForegroundSelected"] = palette.Text;
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MarginProperty, new Thickness(0)),
                new Setter(ListBoxItem.MinHeightProperty, 0d),
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
            },
        });
        if (onSelect is not null)
        {
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is T selected)
                {
                    onSelect(selected);
                }
            };
        }

        if (contextMenu is not null)
        {
            AttachContextMenu(list, contextMenu);
        }

        var empty = BuildEmpty(emptyText, emptyHint);
        empty.IsVisible = items.Count == 0;
        items.CollectionChanged += OnItemsChanged;
        void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => empty.IsVisible = items.Count == 0;

        var body = new Grid();
        body.Children.Add(list);
        body.Children.Add(empty);
        Grid.SetRow(body, 1);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(header);
        root.Children.Add(body);
        if (hint is not null)
        {
            root.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            var hintBlock = new TextBlock
            {
                Text = hint,
                FontSize = 10.5,
                Foreground = palette.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10, 8, 10, 8),
            };
            Grid.SetRow(hintBlock, 2);
            root.Children.Add(hintBlock);
        }

        if (onListReady is not null)
        {
            onListReady(row =>
            {
                if (!items.Contains(row))
                {
                    return;
                }

                list.SelectedItem = row;
                list.ScrollIntoView(row);
            });
        }

        return root;
    }

    /// <summary>行右键菜单：右键命中的行即选中行，菜单项在打开时按当前行生成（原生菜单负责定位与点外关闭）。</summary>
    private static void AttachContextMenu<T>(ListBox list, Func<T, Control, Task> provider)
        where T : class
    {
        // 用 AddHandler + handledEventsToo 订阅：ListBoxItem 选中行时会把 PointerPressed 标为已处理，
        // 普通 += 订阅收不到右键事件，表现为“右键无菜单”。
        list.AddHandler(
            InputElement.PointerPressedEvent,
            (_, e) =>
            {
                if (e.GetCurrentPoint(list).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed)
                {
                    return;
                }

                var control = e.Source as Control;
                while (control is not null and not ListBoxItem)
                {
                    control = control.Parent as Control;
                }

                if (control is ListBoxItem { DataContext: T row })
                {
                    list.SelectedItem = row;
                    // 菜单模型由用例异步构建，先选中行再弹；异常交给页面自己提示（不吞）。
                    _ = provider(row, list);
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    /// <summary>构建空态提示（居中标题 + 说明）。</summary>
    /// <param name="title">标题。</param>
    /// <param name="hint">说明（可空）。</param>
    public static Control Empty(string title, string? hint = null)
    {
        var palette = P;
        var panel = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16),
        };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = palette.Text,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        if (!string.IsNullOrEmpty(hint))
        {
            panel.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 11,
                Foreground = palette.Muted,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        return panel;
    }

    /// <summary>构建横向栈容器。</summary>
    /// <param name="spacing">子项间距（缺省 0）。</param>
    public static StackPanel HStack(double spacing = 0) =>
        new() { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>构建纵向栈容器。</summary>
    /// <param name="spacing">子项间距（缺省 0）。</param>
    public static StackPanel VStack(double spacing = 0) =>
        new() { Orientation = Orientation.Vertical, Spacing = spacing };

    /// <summary>
    /// 构建可自动换行的横向栈：窄容器下折行而不是横向溢出（溢出会被父级裁掉，看起来像组件重叠）。
    /// WrapPanel 没有 Spacing，用子项右 / 下外边距充当间距，子项集合变化后统一补一次。
    /// </summary>
    /// <param name="spacing">子项间距（缺省 2）。</param>
    public static WrapPanel WrapStack(double spacing = 2)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        panel.Children.CollectionChanged += (_, _) =>
        {
            foreach (var child in panel.Children)
            {
                if (child is Control control && control.Margin == default)
                {
                    control.Margin = new Thickness(0, 0, spacing, 2);
                }
            }
        };
        return panel;
    }

    /// <summary>构建协议 Tag（原型 <c>.ntag</c> 配色：HTTP/TLS 蓝、SSH/解密 绿、QUIC/UDP 琥珀、DNS 紫、TCP 灰蓝、ARP/ICMP 红）。</summary>
    /// <param name="text">协议名。</param>
    /// <param name="key">语义色键（http/tls/ssh/dec/sent/quic/udp/clear/modified/dns/mdns/tcp/arp/icmp/tunnel/blocked/unknown）。</param>
    public static Border ProtoTag(string text, string key)
    {
        var palette = P;
        var (bg, fg) = key switch
        {
            "http" or "tls" => (palette.TagBlueBg, palette.TagBlueFg),
            "ssh" or "dec" or "sent" => (palette.TagGreenBg, palette.TagGreenFg),
            "quic" or "udp" or "clear" or "modified" => (palette.TagAmberBg, palette.TagAmberFg),
            "dns" or "mdns" => (palette.TagPurpleBg, palette.TagPurpleFg),
            "arp" or "icmp" or "tunnel" or "blocked" or "dropped" => (palette.TagRedBg, palette.TagRedFg),
            _ => (palette.TagSlateBg, palette.TagSlateFg),
        };
        return Tag(text, bg, fg, 9.5, 17, 3);
    }

    /// <summary>构建国家/归属地码徽标（原型 <c>.cc</c>：LAN 绿、MC 紫、GEO 蓝）。</summary>
    /// <param name="code">两位码或 LAN/MC/??。</param>
    /// <param name="tone">色调（lan/mc/geo）。</param>
    public static Border CcTag(string code, string tone)
    {
        var palette = P;
        var (bg, fg) = tone switch
        {
            "lan" => (palette.TagGreenBg, palette.TagGreenFg),
            "mc" => (palette.TagPurpleBg, palette.TagPurpleFg),
            _ => (palette.TagBlueBg, palette.TagBlueFg),
        };
        return Tag(code, bg, fg, 8.5, 14, 3);
    }

    /// <summary>构建归属质量标签（Exact / High / Inferred / Unknown）。</summary>
    /// <param name="text">显示文本。</param>
    /// <param name="key">质量键（exact/high/inferred/unknown）。</param>
    public static Border OwnerTag(string text, string key)
    {
        var palette = P;
        var (bg, fg) = key switch
        {
            "exact" => (palette.OkBg, palette.OkFg),
            "high" => (palette.TagBlueBg, palette.TagBlueFg),
            "inferred" => (palette.TagAmberBg, palette.TagAmberFg),
            _ => (palette.TagRedBg, palette.TagRedFg),
        };
        return Tag(text, bg, fg, 9.5, 17, 3);
    }

    /// <summary>构建占比条（原型 <c>.stat-cell</c>：细条 + 百分比文本）。</summary>
    /// <param name="percent">百分比（0–100）。</param>
    public static Control PercentBar(double percent)
    {
        var palette = P;
        var width = Math.Clamp(percent, 0, 100);
        var track = new Grid
        {
            Width = 130,
            Height = 6,
            ColumnDefinitions = new ColumnDefinitions($"{Math.Max(0.5, width).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}*,{Math.Max(0.5, 100 - width).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}*"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        track.Children.Add(new Border { Background = palette.Accent, CornerRadius = new CornerRadius(3), Height = 6 });
        var row = HStack(6);
        row.Children.Add(track);
        row.Children.Add(Text(percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%", 9.5, palette.Muted, mono: true));
        return row;
    }

    /// <summary>解析列宽字符串为列定义集合。</summary>
    /// <param name="widths">如 <c>"64,130,*,54"</c>。</param>
    public static ColumnDefinitions BuildColumns(string widths) => new(widths);

    /// <summary>详情坞与主区之间的列分隔条：命中区 10 px、中间 4 px 竖线，拖动或 ←/→ 调坞宽（三个页面共用）。</summary>
    /// <param name="panels">面板服务（坞宽写回 Kernel 布局状态；缺省只调列宽不落盘）。</param>
    public static Control DockSplitter(IPanelService? panels = null) => new DockSplitterBar(panels);

    /// <summary>星号列权重换算基准：1 个星号单位按 120px 设计宽度折成权重，使固定像素列与星号列按同一比例随表格宽度伸缩。</summary>
    private const double StarUnitWeight = 120;

    /// <summary>
    /// 自适应列定义：把每列（像素或星号）统一折算成权重星号列，表格永远填满可用宽度且按设计比例收缩，
    /// 窄窗口 / 窄面板下不再把右侧列裁掉（原实现固定像素列总和超出容器时直接溢出）。
    /// </summary>
    private static ColumnDefinitions BuildColumns<T>(IReadOnlyList<UiColumn<T>> columns)
    {
        var defs = new ColumnDefinitions();
        foreach (var col in columns)
        {
            var weight = col.Width.IsAbsolute
                ? Math.Max(1, col.Width.Value)
                : Math.Max(0.1, col.Width.Value * StarUnitWeight);
            defs.Add(new ColumnDefinition(new GridLength(weight, GridUnitType.Star)));
        }

        return defs;
    }

    private static StackPanel BuildEmpty(string title, string? hint)
    {
        var palette = P;
        var panel = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16),
            IsHitTestVisible = false,
        };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = palette.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        if (!string.IsNullOrEmpty(hint))
        {
            panel.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 10.5,
                Foreground = palette.Muted,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                MaxWidth = 360,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }

        return panel;
    }

    private static Border BuildRow<T>(T item, IReadOnlyList<UiColumn<T>> columns, double rowHeight)
        where T : class
    {
        var palette = P;

        // 列表 Clear / Reset 时 Avalonia 会用 null 内容重建行容器（回收路径），这里给空行，避免单元格取值器 NRE
        if (item is null)
        {
            return new Border { Height = rowHeight, Background = palette.Transparent };
        }

        var grid = new Grid { ColumnDefinitions = BuildColumns(columns), Height = rowHeight };
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var cell = new Border
            {
                Padding = new Thickness(6, 0, 6, 0),
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = col.Cell(item),
            };
            if (col.Right)
            {
                cell.HorizontalAlignment = HorizontalAlignment.Right;
            }

            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        return new Border
        {
            Height = rowHeight,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
    }
}

/// <summary>
/// 详情坞列分隔条（<see cref="Ui.DockSplitter"/>）：视觉仍是 4 px 竖线，但命中区放到 10 px，
/// 拖动或聚焦后按 ←/→ 调**右侧**那一列（详情坞）的像素宽。
/// 自绘而不用 <see cref="GridSplitter"/>：4 px 的命中区落点难对准（指针 / 自动化都容易打偏），
/// 且 GridSplitter 没有键盘调宽。ponytail: 只改右邻列宽（三个页面的坞列都是固定像素），星号列自动让位。
/// </summary>
internal sealed class DockSplitterBar : Border
{
    private readonly IPanelService? _panels;

    /// <summary>坞最小宽度（px）。</summary>
    public const double MinDockWidth = 200;

    /// <summary>主区最小宽度（px）。</summary>
    public const double MinMainWidth = 320;

    private const double HitWidth = 10;
    private const double VisualWidth = 4;
    private const double Step = 16;

    private Grid? _grid;
    private bool _dragging;
    private double _startPointer;
    private double _startWidth;
    private double _appliedWidth;

    /// <summary>构造分隔条。</summary>
    /// <param name="panels">面板服务（拖动 / 键盘调宽结束时写回布局状态；可空）。</param>
    public DockSplitterBar(IPanelService? panels = null)
    {
        _panels = panels;
        Width = HitWidth;
        Background = Brushes.Transparent;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        AutomationProperties.SetName(this, "详情坞宽度分隔条");
        Child = new Border
        {
            Width = VisualWidth,
            Background = Ui.P.Border,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Target() is not { } target)
            {
                return;
            }

            _startWidth = target.ActualWidth;
            _appliedWidth = _startWidth;
            _startPointer = e.GetPosition(_grid).X;
            _dragging = true;
            Focus();
            e.Pointer.Capture(this);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (_dragging && Target() is { } target)
            {
                _appliedWidth = ResizeWidth(_startWidth, e.GetPosition(_grid).X - _startPointer, _grid!.Bounds.Width);
                Apply(target, _appliedWidth);
                e.Handled = true;
            }
        };
        PointerReleased += (_, e) =>
        {
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            e.Pointer.Capture(null);
            // 拖动结束才落盘：拖动过程中每帧都写文件没必要。
            if (!_appliedWidth.Equals(_startWidth) && _panels is not null)
            {
                _panels.DockWidth = _appliedWidth;
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right) || Target() is not { } target)
            {
                return;
            }

            var width = ResizeWidth(target.ActualWidth, e.Key == Key.Left ? -Step : Step, _grid!.Bounds.Width);
            Apply(target, width);
            if (_panels is not null)
            {
                _panels.DockWidth = width;
            }

            e.Handled = true;
        };
    }

    /// <summary>
    /// 按位移算新坞宽：指针右移（或按 →）让坞变窄，结果夹到 <see cref="MinDockWidth"/>–（总宽 − <see cref="MinMainWidth"/>）。
    /// </summary>
    /// <param name="startWidth">起始坞宽（px）。</param>
    /// <param name="delta">位移（px，向右为正）。</param>
    /// <param name="gridWidth">整行可用宽度（px）。</param>
    public static double ResizeWidth(double startWidth, double delta, double gridWidth) =>
        Math.Clamp(startWidth - delta, MinDockWidth, Math.Max(MinDockWidth, gridWidth - MinMainWidth));

    private ColumnDefinition? Target()
    {
        if (Parent is not Grid grid)
        {
            return null;
        }

        var index = Grid.GetColumn(this) + 1;
        _grid = grid;
        return index < grid.ColumnDefinitions.Count ? grid.ColumnDefinitions[index] : null;
    }

    private static void Apply(ColumnDefinition target, double width) => target.Width = new GridLength(width);
}
