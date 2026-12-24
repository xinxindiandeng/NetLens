namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NetLens.Kernel.Models;

/// <summary>
/// 应用选择器对话框（§5 / §21.7.1）：搜索 + 多选 + 选项（含系统应用 / 包含子进程 / 含未来实例 / 排除列表）
/// + 确认/取消。视图零业务逻辑：只绑定 <see cref="AppPickerViewModel"/>，确认成功经
/// <see cref="AppPickerViewModel.Confirmed"/> 关闭并返回生成的 <see cref="AppCaptureSelection"/>。
/// </summary>
internal sealed class AppPickerDialog : Window
{
    private readonly AppPickerViewModel _vm;
    private readonly TextBox _searchBox;
    private readonly TextBox _excludeBox;
    private readonly StackPanel _list;
    private readonly TextBlock _status;
    private readonly TextBlock _selection;
    private readonly TextBlock _filterNote;

    /// <summary>构造应用选择器对话框。</summary>
    /// <param name="vm">应用选择器视图模型（组合根单例；打开前由宿主调用 <see cref="AppPickerViewModel.Reset"/>）。</param>
    public AppPickerDialog(AppPickerViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        _vm = vm;
        var palette = Ui.P;
        Title = "选择应用（按应用抓包）";
        Width = 620;
        Height = 620;
        MinWidth = 520;
        MinHeight = 460;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = palette.Bg;

        // 搜索行：搜索词 + 搜索/刷新（均经用例查询，不直接读进程表）
        _searchBox = Ui.Input(watermark: "搜索应用名 / 路径 / AppId", height: 28);
        _searchBox.TextChanged += (_, _) => _vm.Search = _searchBox.Text ?? string.Empty;
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = ReloadAsync();
                e.Handled = true;
            }
        };
        var searchButton = Ui.Clickable(
            Ui.Text("搜索", 11, palette.Text),
            () => _ = ReloadAsync(),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Grid.SetColumn(_searchBox, 0);
        Grid.SetColumn(searchButton, 1);
        searchRow.Children.Add(_searchBox);
        searchRow.Children.Add(searchButton);

        // 选项行：过滤与选择语义（含系统应用 / 含前台限制 / 包含子进程 / 包含未来新实例）
        var options = new WrapPanel { Orientation = Orientation.Horizontal };
        var systemCheck = OptionCheck("含系统应用", _vm.IncludeSystem, on =>
        {
            _vm.IncludeSystem = on;
            _ = ReloadAsync();
        });
        options.Children.Add(systemCheck);
        options.Children.Add(OptionCheck("含后台应用", _vm.IncludeBackground, on => _vm.IncludeBackground = on));
        options.Children.Add(OptionCheck("仅前台窗口", _vm.OnlyWithWindow, on =>
        {
            _vm.OnlyWithWindow = on;
            _ = ReloadAsync();
        }));
        options.Children.Add(OptionCheck("包含子进程", _vm.IncludeChildren, on => _vm.IncludeChildren = on));
        options.Children.Add(OptionCheck("包含未来新实例", _vm.IncludeFutureInstances, on => _vm.IncludeFutureInstances = on));
        _filterNote = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: false);
        _filterNote.IsVisible = false;

        // 排除列表：逗号 / 分号 / 换行分隔（AppId 归排除应用，其余按选择器解析）
        _excludeBox = Ui.Input(watermark: "排除列表（可选）：AppId 或选择器，逗号分隔，如 helper, pid:160", height: 26);
        _excludeBox.TextChanged += (_, _) => _vm.ExcludeText = _excludeBox.Text ?? string.Empty;

        // 候选列表（多选；多开应用合并显示实例数）
        _list = new StackPanel { Spacing = 4 };
        var listScroll = new ScrollViewer
        {
            Content = _list,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var listCard = Ui.Card(listScroll, new Thickness(8));

        // 底部：选择摘要 + 状态 + 取消/确定
        _selection = Ui.Text("尚未选择应用", 10.5, palette.Muted);
        _status = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        _status.MaxWidth = 360;
        var cancel = Ui.Clickable(
            Ui.Text("取消", 11, palette.Text),
            () => Close(),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 5, 12, 5));
        var confirm = Ui.Clickable(
            Ui.Text("确定", 11, palette.AccentFg, FontWeight.SemiBold),
            () => _vm.Confirm(),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(14, 5, 14, 5));
        var actions = Ui.HStack(8);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(_selection, 0);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(actions, 2);
        footer.Children.Add(_selection);
        footer.Children.Add(_status);
        footer.Children.Add(actions);

        var body = Ui.VStack(10);
        body.Margin = new Thickness(14);
        body.Children.Add(searchRow);
        body.Children.Add(options);
        body.Children.Add(_filterNote);
        body.Children.Add(Ui.Text("排除列表", 10.5, palette.Muted, FontWeight.SemiBold));
        body.Children.Add(_excludeBox);
        body.Children.Add(listCard);
        body.Children.Add(footer);
        listCard.MinHeight = 300;
        listCard.MaxHeight = 380;
        Content = body;

        _vm.PropertyChanged += OnViewModelChanged;
        _vm.Confirmed += OnConfirmed;
        Opened += async (_, _) => await ReloadAsync().ConfigureAwait(true);
        Closed += (_, _) =>
        {
            _vm.PropertyChanged -= OnViewModelChanged;
            _vm.Confirmed -= OnConfirmed;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
    }

    private async Task ReloadAsync()
    {
        await _vm.RefreshAsync().ConfigureAwait(true);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshView();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshView);
        }
    }

    private void OnConfirmed(object? sender, AppCaptureSelection selection) => Close(selection);

    private void RefreshView()
    {
        _status.Text = _vm.StatusText;
        _selection.Text = _vm.SelectionSummary;
        var note = _vm.FilterNote;
        _filterNote.Text = note ?? string.Empty;
        _filterNote.IsVisible = note is not null;
        RebuildList();
    }

    private void RebuildList()
    {
        var palette = Ui.P;
        _list.Children.Clear();
        if (!_vm.HasApps)
        {
            var empty = _vm.IsAvailable ? "没有匹配的运行中应用（可调整搜索或勾选「含系统应用」后刷新）" : $"应用候选不可用：{_vm.UnavailableReason ?? "当前平台不支持"}";
            _list.Children.Add(Ui.Text(empty, 11, palette.Muted));
            return;
        }

        foreach (var app in _vm.Apps)
        {
            // 第一行：勾选标记 + 候选名 + 实例数 + 标签（系统 / 管理员提升 / 是否有可见窗口）
            var top = Ui.HStack(8);
            top.Children.Add(Ui.Text(app.IsSelected ? "☑" : "☐", 13, app.IsSelected ? palette.AccentText : palette.Muted));
            var name = Ui.Text(app.Name, 12, app.IsSelected ? palette.AccentText : palette.Text, app.IsSelected ? FontWeight.SemiBold : FontWeight.Normal, ellipsis: true);
            top.Children.Add(name);
            top.Children.Add(Ui.Text(app.InstanceText, 10.5, palette.Muted, mono: true));
            if (app.IsSystem)
            {
                top.Children.Add(Ui.Tag("系统", palette.TagSlateBg, palette.TagSlateFg, 9.5, 17, 3));
            }

            if (app.IsElevated)
            {
                top.Children.Add(Ui.Tag(app.ElevationLabel, palette.TagAmberBg, palette.TagAmberFg, 9.5, 17, 3));
            }

            top.Children.Add(Ui.Tag(
                app.WindowLabel,
                app.HasWindow ? palette.TagGreenBg : palette.TagSlateBg,
                app.HasWindow ? palette.TagGreenFg : palette.TagSlateFg,
                9.5,
                17,
                3));

            // 第二行：发布者 + 路径（均省略显示，整行可点击切换勾选态）
            var bottom = Ui.HStack(6);
            var publisher = Ui.Text(app.PublisherText, 10, palette.Muted, ellipsis: true);
            publisher.MaxWidth = 180;
            bottom.Children.Add(publisher);
            var path = Ui.Text(app.PathText, 10, palette.Muted, ellipsis: true);
            path.MaxWidth = 280;
            bottom.Children.Add(path);
            var row = Ui.VStack(2);
            row.Children.Add(top);
            row.Children.Add(bottom);

            var captured = app;
            var body = Ui.Clickable(
                row,
                () => _vm.ToggleSelect(captured),
                bg: app.IsSelected ? palette.Selected : palette.Surface,
                border: app.IsSelected ? palette.Accent : palette.Border,
                radius: 6,
                padding: new Thickness(8, 5, 8, 5));
            _list.Children.Add(body);
        }
    }

    private static CheckBox OptionCheck(string text, bool initial, Action<bool> onChange)
    {
        var palette = Ui.P;
        var check = new CheckBox
        {
            Content = text,
            IsChecked = initial,
            FontSize = 11,
            Foreground = palette.Text,
            Margin = new Thickness(0, 0, 10, 0),
            MinHeight = 0,
            Padding = new Thickness(4, 2, 4, 2),
        };
        check.Click += (_, _) => onChange(check.IsChecked == true);
        return check;
    }
}
