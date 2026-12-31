namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NetLens.Kernel.Menus;

/// <summary>菜单行类型（§24.1 原型 <c>renderContextMenuDesktop</c>）。</summary>
internal enum ContextMenuRowKind
{
    /// <summary>可点击菜单项（含禁用项：禁用项灰显并在右侧展示原因，不裁剪）。</summary>
    Item,

    /// <summary>分组分隔线（<c>.ctx-sep</c>）。</summary>
    Separator,

    /// <summary>插件分组标题（<c>.ctx-group</c>）。</summary>
    GroupHeader,
}

/// <summary>菜单渲染行：一个条目 / 一条分隔线 / 一个分组标题。</summary>
/// <param name="Kind">行类型。</param>
/// <param name="Item">条目（仅 <see cref="ContextMenuRowKind.Item"/>）。</param>
/// <param name="Text">分隔线 / 分组标题文本。</param>
internal sealed record ContextMenuRow(ContextMenuRowKind Kind, ContextMenuItem? Item = null, string? Text = null);

/// <summary>
/// 上下文菜单模型渲染器（§24.1 / 原型 <c>.ctx-menu.win</c>）：把 <see cref="ContextMenuItem"/> 列表按原型分组顺序
/// 渲染为自绘弹层（图标 16 + 文案 + 右对齐快捷键或禁用原因，分组线、插件分组标题、悬停/键盘高亮、危险项红字），
/// 等待用户选择后返回命令 Id（关闭未选返回 <c>null</c>）。菜单项文案、禁用原因与快捷键全部来自模型。
/// </summary>
internal static class ContextMenuView
{
    private const double MenuMinWidth = 252;
    private const double MenuMaxWidth = 330;
    private const double ItemHeight = 30;
    private const double IconSize = 13;

    /// <summary>包行 / 载荷选区的原型分组顺序表：命令 Id → (分组序号，组内序号)。</summary>
    private static readonly Dictionary<string, (int Group, int Order)> PrototypeOrder = new(StringComparer.Ordinal)
    {
        ["packet.open.detail"] = (0, 0),
        ["packet.binary.open"] = (0, 1),
        ["packet.bookmark.toggle"] = (0, 2),
        ["packet.copy.summary"] = (1, 0),
        ["packet.copy.hex"] = (1, 1),
        ["packet.copy.text"] = (1, 2),
        ["packet.copy.carray"] = (1, 3),
        ["packet.copy.base64"] = (1, 4),
        ["packet.copy.curl"] = (1, 5),
        ["packet.note.add"] = (2, 0),
        ["packet.knowledge.query"] = (2, 1),
        ["packet.trait.explain"] = (2, 2),
        ["packet.analyze.ai"] = (2, 3),
        ["packet.modify.draft"] = (2, 4),
        ["packet.filter.app"] = (3, 0),
        ["packet.filter.proto"] = (3, 1),
        ["session.follow"] = (3, 2),
        ["packet.export.selected"] = (4, 0),
        ["payload.binary.open"] = (0, 0),
        ["payload.copy.hex"] = (1, 0),
        ["payload.copy.hex.offsets"] = (1, 1),
        ["payload.copy.text"] = (1, 2),
        ["payload.copy.carray"] = (1, 3),
        ["payload.copy.base64"] = (1, 4),
        ["payload.field.explain"] = (2, 0),
        ["payload.note.add"] = (2, 1),
        ["payload.modify.draft"] = (2, 2),
        ["payload.find.next"] = (2, 3),
        ["viewer.find.open"] = (2, 4),
        ["viewer.find.next"] = (2, 5),
        ["viewer.find.prev"] = (2, 6),
    };

    private static readonly string[] PrototypeMarkers =
    [
        "packet.open.detail",
        "packet.binary.open",
        "packet.copy.summary",
        "payload.binary.open",
        "payload.copy.hex",
    ];

    /// <summary>
    /// 把菜单模型排成渲染行（纯函数，无 UI 依赖）：包行 / 载荷选区按原型分组与顺序排列；
    /// 其它目标（应用标签、事务行、旧动作序列）按 <see cref="ContextMenuItem.Section"/> 分组回退。
    /// </summary>
    /// <param name="items">菜单项（可含禁用项；不负责过滤隐藏项）。</param>
    public static IReadOnlyList<ContextMenuRow> BuildRows(IReadOnlyList<ContextMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new List<ContextMenuRow>();
        if (items.Count == 0)
        {
            return rows;
        }

        var prototype = items.Any(item => PrototypeMarkers.Contains(item.CommandId, StringComparer.Ordinal));
        var ordered = items
            .Select((item, index) =>
            {
                var plugin = !string.IsNullOrEmpty(item.Owner) && !string.Equals(item.Owner, ContextMenuOptions.CoreOwner, StringComparison.OrdinalIgnoreCase);
                int group;
                int order;
                if (plugin)
                {
                    (group, order) = (5, item.Order);
                }
                else if (prototype && PrototypeOrder.TryGetValue(item.CommandId, out var rank))
                {
                    (group, order) = rank;
                }
                else if (prototype)
                {
                    (group, order) = (4 + Math.Max(0, (int)item.Section / 10), item.Order);
                }
                else
                {
                    (group, order) = ((int)item.Section, item.Order);
                }

                return (Item: item, Index: index, Group: group, Order: order, Plugin: plugin);
            })
            .OrderBy(entry => entry.Group)
            .ThenBy(entry => entry.Order)
            .ThenBy(entry => entry.Index)
            .ToList();

        var currentGroup = int.MinValue;
        string? currentOwner = null;
        foreach (var entry in ordered)
        {
            if (entry.Group != currentGroup)
            {
                if (rows.Count > 0)
                {
                    rows.Add(new ContextMenuRow(ContextMenuRowKind.Separator));
                }

                currentGroup = entry.Group;
                currentOwner = null;
            }

            if (entry.Plugin)
            {
                var owner = string.IsNullOrWhiteSpace(entry.Item.Owner) ? "plugin" : entry.Item.Owner;
                if (!string.Equals(currentOwner, owner, StringComparison.Ordinal))
                {
                    rows.Add(new ContextMenuRow(ContextMenuRowKind.GroupHeader, Text: $"插件 · {owner}（Plugin 分区）"));
                    currentOwner = owner;
                }
            }

            rows.Add(new ContextMenuRow(ContextMenuRowKind.Item, entry.Item));
        }

        return rows;
    }

    /// <summary>在指定控件处弹出菜单并等待选择（关闭未选返回 <c>null</c>）。</summary>
    /// <param name="anchor">弹层锚点控件（菜单在鼠标位置展开）。</param>
    /// <param name="items">菜单项（已由调用方按能力裁剪 / 置禁用态）。</param>
    public static Task<string?> ShowAsync(Control anchor, IReadOnlyList<ContextMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(items);
        var completion = new TaskCompletionSource<string?>();
        var rows = BuildRows(items);
        if (rows.Count == 0)
        {
            completion.TrySetResult(null);
            return completion.Task;
        }

        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 0 };
        var entries = new List<MenuEntry>();
        foreach (var row in rows)
        {
            switch (row.Kind)
            {
                case ContextMenuRowKind.Separator:
                    stack.Children.Add(new Border
                    {
                        Height = 1,
                        Margin = new Thickness(6, 4, 6, 4),
                        Background = palette.Divider,
                    });
                    break;
                case ContextMenuRowKind.GroupHeader:
                    stack.Children.Add(new TextBlock
                    {
                        Text = row.Text ?? string.Empty,
                        FontSize = 10.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = palette.Muted,
                        Margin = new Thickness(10, 6, 10, 3),
                        VerticalAlignment = VerticalAlignment.Center,
                    });
                    break;
                default:
                    if (row.Item is { } item)
                    {
                        entries.Add(BuildItem(item, stack));
                    }

                    break;
            }
        }

        var scroller = new ScrollViewer
        {
            MaxHeight = 720,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack,
        };
        var panel = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            MinWidth = MenuMinWidth,
            MaxWidth = MenuMaxWidth,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 24, OffsetY = 8, Color = Color.FromArgb(0x30, 0, 0, 0) }),
            Focusable = true,
            Child = scroller,
        };

        var popup = new Popup
        {
            Child = panel,
            PlacementTarget = anchor,
            Placement = PlacementMode.Pointer,
            IsLightDismissEnabled = true,
        };

        var highlight = -1;

        void ApplyHighlight()
        {
            for (var i = 0; i < entries.Count; i++)
            {
                entries[i].Root.Background = i == highlight ? palette.Selected : palette.Transparent;
            }
        }

        void MoveHighlight(int delta)
        {
            if (entries.Count == 0)
            {
                return;
            }

            // 从当前高亮项出发按方向逐个试探，跳过禁用项；到边界时回绕
            var cursor = highlight < 0 ? (delta > 0 ? -1 : entries.Count) : highlight;
            for (var step = 0; step < entries.Count; step++)
            {
                cursor = ((cursor + delta) % entries.Count + entries.Count) % entries.Count;
                if (entries[cursor].Enabled)
                {
                    highlight = cursor;
                    ApplyHighlight();
                    return;
                }
            }
        }

        void Choose(MenuEntry entry)
        {
            if (!entry.Enabled)
            {
                return;
            }

            completion.TrySetResult(entry.CommandId);
            popup.IsOpen = false;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var index = i;
            var entry = entries[i];
            entry.Root.PointerEntered += (_, _) =>
            {
                if (entry.Enabled)
                {
                    highlight = index;
                    ApplyHighlight();
                }
            };
            entry.Root.PointerExited += (_, _) =>
            {
                if (highlight == index)
                {
                    highlight = -1;
                    ApplyHighlight();
                }
            };
            entry.Root.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(entry.Root).Properties.IsLeftButtonPressed)
                {
                    Choose(entry);
                    e.Handled = true;
                }
            };
        }

        panel.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down:
                    MoveHighlight(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    MoveHighlight(-1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (highlight >= 0 && highlight < entries.Count)
                    {
                        Choose(entries[highlight]);
                    }

                    e.Handled = true;
                    break;
                case Key.Escape:
                    completion.TrySetResult(null);
                    popup.IsOpen = false;
                    e.Handled = true;
                    break;
            }
        };

        popup.Closed += (_, _) => Dispatcher.UIThread.Post(() => completion.TrySetResult(null));
        popup.Opened += (_, _) =>
        {
            // 原型 .ctx-menu：max-height = 可用高度 - 展开位置 - 8px，超出滚动而不是被屏幕裁掉
            ConstrainMenuHeight(panel, scroller);
            Dispatcher.UIThread.Post(() => panel.Focus(), DispatcherPriority.Input);
        };
        popup.Open();
        return completion.Task;
    }

    /// <summary>
    /// 兼容尚未接入菜单模型的面板：把「文案 + 动作」序列渲染成单组菜单，选中即执行。
    /// </summary>
    /// <param name="anchor">弹层锚点控件。</param>
    /// <param name="items">动作序列。</param>
    public static async Task ShowActionsAsync(Control anchor, IReadOnlyList<(string Text, Action Invoke)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return;
        }

        var model = items
            .Select((item, index) => new ContextMenuItem($"action.{index}", item.Text, ContextMenuSection.Primary, index))
            .ToList();
        if (await ShowAsync(anchor, model).ConfigureAwait(true) is not { } commandId)
        {
            return;
        }

        if (int.TryParse(commandId.AsSpan("action.".Length), out var index) && index >= 0 && index < items.Count)
        {
            items[index].Invoke();
        }
    }

    private sealed class MenuEntry
    {
        public required Border Root { get; init; }

        public required string CommandId { get; init; }

        public bool Enabled { get; init; }
    }

    /// <summary>按屏幕工作区与弹层当前位置约束菜单最大高度（原型 max-height 规则），超出部分滚动。</summary>
    private static void ConstrainMenuHeight(Control panel, ScrollViewer scroller)
    {
        var topLevel = TopLevel.GetTopLevel(panel);
        var screens = topLevel?.Screens;
        if (topLevel is null || screens is null || panel.Bounds.Height <= 0)
        {
            return;
        }

        var scaling = topLevel.RenderScaling <= 0 ? 1 : topLevel.RenderScaling;
        var origin = panel.PointToScreen(new Point(0, 0));
        var screen = screens.ScreenFromPoint(origin) ?? screens.Primary;
        if (screen is null)
        {
            return;
        }

        var bottom = screen.WorkingArea.Y + screen.WorkingArea.Height;
        var available = (bottom - origin.Y) / scaling - 16;
        if (available > 120)
        {
            scroller.MaxHeight = Math.Min(720, available);
        }
    }

    private static MenuEntry BuildItem(ContextMenuItem item, Panel parent)
    {
        var palette = Ui.P;
        var isChecked = item.State is ContextMenuItemState.Checked or ContextMenuItemState.CheckedDisabled;
        var isDisabled = item.State is ContextMenuItemState.Disabled or ContextMenuItemState.CheckedDisabled;
        var foreground = isDisabled ? palette.Muted : item.IsDangerous ? palette.BadFg : palette.Text;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("16,*,Auto"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // 原型 .ci-ico：图标固定 16px 槽位、统一弱化色（禁用项随整行 opacity .55）
        var iconColor = isDisabled || !item.IsDangerous ? palette.Muted : palette.BadFg;
        grid.Children.Add(Ui.Icon(string.IsNullOrWhiteSpace(item.IconKey) ? "chevron" : item.IconKey, IconSize, iconColor));

        var label = Ui.Text((isChecked ? "✓ " : string.Empty) + item.Label, 12, foreground, ellipsis: true);
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        if (isDisabled)
        {
            var why = Ui.Text(item.DisabledReason ?? "不可用", 10, palette.Muted, ellipsis: true);
            why.MaxWidth = 118;
            why.TextAlignment = TextAlignment.Right;
            why.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(why, 2);
            grid.Children.Add(why);
        }
        else if (!string.IsNullOrWhiteSpace(item.Shortcut))
        {
            var shortcut = Ui.Text(item.Shortcut, 10, palette.Muted, mono: true);
            shortcut.HorizontalAlignment = HorizontalAlignment.Right;
            shortcut.Margin = new Thickness(14, 0, 0, 0);
            Grid.SetColumn(shortcut, 2);
            grid.Children.Add(shortcut);
        }

        var root = new Border
        {
            Height = ItemHeight,
            Padding = new Thickness(9, 0, 9, 0),
            CornerRadius = new CornerRadius(5),
            Background = palette.Transparent,
            Opacity = isDisabled ? 0.55 : 1,
            Cursor = isDisabled ? Cursor.Default : new Cursor(StandardCursorType.Hand),
            Child = grid,
        };
        if (isDisabled && !string.IsNullOrWhiteSpace(item.DisabledReason))
        {
            ToolTip.SetTip(root, item.DisabledReason);
        }

        parent.Children.Add(root);
        return new MenuEntry
        {
            Root = root,
            CommandId = item.CommandId,
            Enabled = !isDisabled,
        };
    }
}
