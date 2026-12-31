namespace NetLens.UI;

using Avalonia.Controls;
using Avalonia.Threading;
using NetLens.Kernel.Menus;

/// <summary>
/// 上下文菜单模型渲染器（§24.1）：把 <see cref="ContextMenuItem"/> 列表按分组顺序渲染成平台原生菜单，
/// 等待用户选择后返回命令 Id（关闭未选返回 <c>null</c>）。菜单项文案、禁用原因与快捷键全部来自模型，
/// 视图只负责呈现与回传选择，不决定可用性。
/// </summary>
internal static class ContextMenuView
{
    /// <summary>在指定控件处弹出菜单并等待选择。</summary>
    /// <param name="anchor">弹层锚点控件（菜单在鼠标位置展开）。</param>
    /// <param name="items">菜单项（已由调用方按能力裁剪）。</param>
    public static Task<string?> ShowAsync(Control anchor, IReadOnlyList<ContextMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(items);
        var completion = new TaskCompletionSource<string?>();
        var menu = new ContextMenu();
        ContextMenuSection? section = null;
        foreach (var item in items.OrderBy(entry => entry.Section).ThenBy(entry => entry.Order))
        {
            if (section is { } previous && previous != item.Section)
            {
                menu.Items.Add(new Separator());
            }

            section = item.Section;
            menu.Items.Add(BuildItem(item, completion));
        }

        // Closing 在点击项之后触发（顺序依赖平台）；延后一拍再回写“未选”，点击结果优先。
        menu.Closing += (_, _) => Dispatcher.UIThread.Post(() => completion.TrySetResult(null));
        menu.Open(anchor);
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
        if (await ShowAsync(anchor, model).ConfigureAwait(true) is not { } commandId) return;
        if (int.TryParse(commandId.AsSpan("action.".Length), out var index) && index >= 0 && index < items.Count)
        {
            items[index].Invoke();
        }
    }

    private static MenuItem BuildItem(ContextMenuItem item, TaskCompletionSource<string?> completion)
    {
        var isChecked = item.State is ContextMenuItemState.Checked or ContextMenuItemState.CheckedDisabled;
        var isDisabled = item.State is ContextMenuItemState.Disabled or ContextMenuItemState.CheckedDisabled;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var label = Ui.Text(
            (isChecked ? "✓ " : string.Empty) + item.Label,
            11.5,
            isDisabled ? Ui.P.Muted : Ui.P.Text);
        header.Children.Add(label);
        if (!string.IsNullOrWhiteSpace(item.Shortcut))
        {
            var shortcut = Ui.Text(item.Shortcut, 10.5, Ui.P.Muted);
            Grid.SetColumn(shortcut, 1);
            header.Children.Add(shortcut);
        }

        var menuItem = new MenuItem
        {
            Header = header,
            IsEnabled = !isDisabled,
        };
        if (isDisabled && !string.IsNullOrWhiteSpace(item.DisabledReason))
        {
            ToolTip.SetTip(menuItem, item.DisabledReason);
        }

        menuItem.Click += (_, _) => completion.TrySetResult(item.CommandId);
        return menuItem;
    }
}
