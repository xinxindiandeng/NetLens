namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.UI.Services;

/// <summary>
/// 插件设置页（M15 / 插件中心）：左侧插件列表（形态 / 状态 / 能力 / 失败次数），右侧详情、11 项权限开关与
/// 加载 / 卸载 / 重载 / 启停 / 应用权限操作；权限默认全关，界面明文说明各项含义，实际操作经
/// <see cref="PluginCenterViewModel"/> → <c>ManagePluginsUseCase</c>。
/// </summary>
internal sealed class PluginCenterPage
{
    private readonly MainWindow _host;
    private readonly PluginCenterViewModel _vm;
    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly TextBlock _status;
    private readonly TextBlock _detailTitle;
    private readonly TextBlock _detailBody;
    private readonly List<(string Name, CheckBox Box)> _checks = [];

    /// <summary>构建插件设置页。</summary>
    /// <param name="host">宿主窗口（异常兜底 / 核心调度）。</param>
    /// <param name="vm">插件中心视图模型。</param>
    public PluginCenterPage(MainWindow host, PluginCenterViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        _status = Ui.Text(vm.StatusText, 10.5, palette.Muted, ellipsis: true);
        _status.TextWrapping = TextWrapping.Wrap;

        var header = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(14, 12, 14, 8),
            Children =
            {
                Ui.Text("插件中心（M15）", 15, palette.Text, FontWeight.SemiBold),
                Ui.Text(
                    "权限默认全拒绝，逐项授权才生效；撤销权限后已加载插件立即卸载；连续 3 次失败自动禁用（PLG-2002）。进程外宿主与格式中心权限门控已接入，插件设置页不执行插件代码。",
                    10.5,
                    palette.Muted),
            },
        };
        var hint = (TextBlock)header.Children[1];
        hint.TextWrapping = TextWrapping.Wrap;

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(14, 0, 14, 8),
        };
        toolbar.Children.Add(PageButton("重新发现", () => RunAsync(async () =>
        {
            await _vm.RefreshAsync(discover: true).ConfigureAwait(true);
            Sync();
        }), accent: true));
        toolbar.Children.Add(PageButton("刷新列表", () => RunAsync(async () =>
        {
            await _vm.RefreshAsync(discover: false).ConfigureAwait(true);
            Sync();
        })));
        toolbar.Children.Add(_status);

        // 左侧插件列表
        var left = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = new ScrollViewer
            {
                Content = _list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        // 右侧详情 + 权限 + 操作
        _detailTitle = Ui.Text("未选择插件", 12.5, palette.Text, FontWeight.SemiBold);
        _detailBody = Ui.Text(_vm.SelectedDetail, 10.5, palette.Muted);
        _detailBody.TextWrapping = TextWrapping.Wrap;
        var permissionTitle = Ui.Text("权限（默认全关；勾选后点「应用权限」才生效）", 10.5, palette.Muted);
        var permissionPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, label) in PluginCenterViewModel.PermissionOptions)
        {
            var box = new CheckBox { Content = label, FontSize = 10.5, Foreground = palette.Text, Margin = new Thickness(0, 2, 12, 2) };
            _checks.Add((name, box));
            permissionPanel.Children.Add(box);
        }

        var actionPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        actionPanel.Children.Add(PageButton("加载", () => RunSelectedAsync(id => _vm.LoadAsync(id))));
        actionPanel.Children.Add(PageButton("卸载", () => RunSelectedAsync(id => _vm.UnloadAsync(id))));
        actionPanel.Children.Add(PageButton("重载", () => RunSelectedAsync(id => _vm.ReloadAsync(id))));
        actionPanel.Children.Add(PageButton("启用 / 禁用", () => RunSelectedAsync(id =>
            _vm.SetEnabledAsync(id, _vm.Selected?.State == "disabled"))));
        actionPanel.Children.Add(PageButton("应用权限", ApplyPermissionsAsync, accent: true));

        var right = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new ScrollViewer
            {
                Content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        _detailTitle,
                        _detailBody,
                        Ui.Separator(),
                        permissionTitle,
                        permissionPanel,
                        actionPanel,
                    },
                },
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("300,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 0, 14, 12),
        };
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        grid.Children.Add(header);
        Grid.SetRow(toolbar, 1);
        grid.Children.Add(toolbar);
        Grid.SetRow(body, 2);
        grid.Children.Add(body);
        Root = grid;

        Sync();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>进入页面时刷新插件列表（重新发现）。</summary>
    public Task ActivateAsync()
    {
        Sync();
        return _host.RunSafeAsync(async () =>
        {
            await _vm.RefreshAsync(discover: true).ConfigureAwait(true);
            Sync();
        });
    }

    private async Task RunSelectedAsync(Func<string, Task<bool>> action)
    {
        if (_vm.Selected is not { } selected)
        {
            Sync("请先在左侧选择一个插件。");
            return;
        }

        await _host.RunSafeAsync(async () =>
        {
            await action(selected.Id).ConfigureAwait(true);
            Sync();
        }).ConfigureAwait(true);
    }

    private async Task ApplyPermissionsAsync()
    {
        if (_vm.Selected is not { } selected)
        {
            Sync("请先在左侧选择一个插件，再应用权限。");
            return;
        }

        var permissions = new PluginPermissionsDto();
        foreach (var (name, box) in _checks)
        {
            permissions = PluginCenterViewModel.WithPermission(permissions, name, box.IsChecked == true);
        }

        await _host.RunSafeAsync(async () =>
        {
            await _vm.GrantAsync(selected.Id, permissions).ConfigureAwait(true);
            Sync();
        }).ConfigureAwait(true);
    }

    private Task RunAsync(Func<Task> action) => _host.RunSafeAsync(action);

    private void Sync(string? statusOverride = null)
    {
        var palette = Ui.P;
        _status.Text = statusOverride ?? _vm.StatusText;

        // 左侧列表
        _list.Children.Clear();
        if (_vm.Plugins.Count == 0)
        {
            var empty = Ui.Text("未发现插件。把插件目录放到插件根目录后点「重新发现」。", 10.5, palette.Muted);
            empty.TextWrapping = TextWrapping.Wrap;
            _list.Children.Add(empty);
        }
        else
        {
            foreach (var plugin in _vm.Plugins)
            {
                var selected = _vm.Selected is { } current && string.Equals(current.Id, plugin.Id, StringComparison.OrdinalIgnoreCase);
                var name = Ui.Text(plugin.Name, 11, palette.Text, FontWeight.SemiBold, ellipsis: true);
                var meta = Ui.Text(
                    $"{plugin.Id} · v{plugin.Version} · {PluginCenterViewModel.KindLabel(plugin.Kind)} · {PluginCenterViewModel.StateLabel(plugin.State)}{(plugin.FailureCount > 0 ? $" · 失败 {plugin.FailureCount}" : string.Empty)}",
                    9.5,
                    palette.Muted,
                    ellipsis: true,
                    mono: true);
                var row = new StackPanel { Spacing = 2, Children = { name, meta } };
                _list.Children.Add(Ui.Clickable(
                    row,
                    () =>
                    {
                        _vm.Selected = plugin;
                        Sync();
                    },
                    bg: selected ? palette.Selected : palette.Surface,
                    hover: palette.Hover,
                    border: palette.Border,
                    radius: 6,
                    padding: new Thickness(8, 5, 8, 5)));
            }
        }

        // 右侧详情
        _detailTitle.Text = _vm.SelectedTitle;
        _detailBody.Text = _vm.SelectedDetail;
        var granted = _vm.Selected?.GrantedPermissions;
        foreach (var (name, box) in _checks)
        {
            box.IsChecked = granted is not null && PluginCenterViewModel.PermissionEnabled(granted, name);
            box.IsEnabled = granted is not null;
        }

    }

    private static Border PageButton(string label, Func<Task> action, bool accent = false)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(label, 10.5, accent ? palette.AccentFg : palette.Muted, accent ? FontWeight.SemiBold : FontWeight.Normal),
            () => _ = action(),
            bg: accent ? palette.Accent : null,
            hover: accent ? palette.Accent : null,
            border: accent ? null : palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
    }
}
