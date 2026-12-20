namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using TKCode.Arc;

/// <summary>会话与包（资料库）页：现有 MainViewModel 行为不变，只换成 Arc 控件与表格。</summary>
internal static class LibraryPage
{
    /// <summary>构建资料库页。</summary>
    public static Control Build(MainViewModel vm, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(vm);
        var mono = new FontFamily("Consolas");
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(8),
            DataContext = vm,
        };

        var toolbar = BuildToolbar(vm, host);
        Grid.SetRow(toolbar, 0);
        root.Children.Add(toolbar);

        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), Margin = new Thickness(0, 8, 0, 0) };
        var left = BuildSidebar(vm, host);
        Grid.SetColumn(left, 0);
        content.Children.Add(left);

        var right = new Grid { RowDefinitions = new RowDefinitions("*,260"), Margin = new Thickness(8, 0, 0, 0) };
        var packets = BuildPacketTable(vm, host);
        Grid.SetRow(packets, 0);
        right.Children.Add(packets);

        var detail = new Textarea
        {
            Label = "协议树详情",
            IsReadOnly = true,
            FontFamily = mono,
            FontSize = 12,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        detail.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.DetailText)));
        Grid.SetRow(detail, 1);
        right.Children.Add(detail);

        Grid.SetColumn(right, 1);
        content.Children.Add(right);
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        return root;
    }

    private static WrapPanel BuildToolbar(MainViewModel vm, MainWindow host)
    {
        var panel = new WrapPanel();

        var importBox = new Input { Placeholder = "pcap / pcapng / har 路径", Width = 280, Margin = new Thickness(0, 0, 8, 0) };
        importBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ImportPath)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(importBox);
        panel.Children.Add(CommandButton("导入", () => vm.ImportAsync(), host));

        panel.Children.Add(CommandButton("刷新会话", () => vm.RefreshAsync(), host, new Thickness(8, 0, 8, 0)));

        var format = new Combobox { ItemsSource = vm.ExportFormats, Width = 120, Margin = new Thickness(0, 0, 8, 0) };
        format.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(MainViewModel.Format)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(format);

        var exportBox = new Input { Placeholder = "留空导出到临时目录", Width = 260, Margin = new Thickness(0, 0, 8, 0) };
        exportBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.ExportPath)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(exportBox);
        panel.Children.Add(CommandButton("导出", () => vm.ExportAsync(), host));
        return panel;
    }

    private static StackPanel BuildSidebar(MainViewModel vm, MainWindow host)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 8, 0) };

        var sessions = new Table { ItemsSource = vm.Sessions, IsSelectable = true, Caption = "会话", EmptyMessage = "还没有会话：先导入抓包文件。" };
        sessions.Columns.Add(new DataTableColumn { Header = "会话", Binding = new Binding(nameof(RowItem.Text)) });
        sessions.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItems.Count > 0 && e.SelectedItems[0] is RowItem item)
            {
                _ = host.RunSafeAsync(() => vm.OpenSessionAsync(item.Id));
            }
        };
        panel.Children.Add(sessions);

        var filterRow = new DockPanel();
        var apply = CommandButton("应用", () => vm.ApplyFilterAsync(), host);
        DockPanel.SetDock(apply, Dock.Right);
        filterRow.Children.Add(apply);
        var filterBox = new Input { Placeholder = "例如 tcp.port == 80", FontFamily = new FontFamily("Consolas") };
        filterBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.FilterExpression)) { Mode = BindingMode.TwoWay });
        filterRow.Children.Add(filterBox);
        AddLabeled(panel, "显示过滤器", filterRow);

        var searchRow = new DockPanel();
        var search = CommandButton("搜索", () => vm.SearchAsync(), host);
        DockPanel.SetDock(search, Dock.Right);
        searchRow.Children.Add(search);
        var searchBox = new Input { Placeholder = "载荷关键字", FontFamily = new FontFamily("Consolas") };
        searchBox.Bind(TextBox.TextProperty, new Binding(nameof(MainViewModel.SearchText)) { Mode = BindingMode.TwoWay });
        searchRow.Children.Add(searchBox);
        AddLabeled(panel, "搜索（载荷关键字）", searchRow);

        var hits = new Table { ItemsSource = vm.SearchHits, IsSelectable = true, Height = 160, EmptyMessage = "无搜索结果。" };
        hits.Columns.Add(new DataTableColumn { Header = "命中", Binding = new Binding(nameof(RowItem.Text)) });
        hits.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItems.Count > 0 && e.SelectedItems[0] is RowItem item)
            {
                _ = host.RunSafeAsync(() => vm.InspectPacketAsync(item.Id));
            }
        };
        panel.Children.Add(hits);
        return panel;
    }

    private static Table BuildPacketTable(MainViewModel vm, MainWindow host)
    {
        var table = new Table { ItemsSource = vm.Packets, IsSelectable = true, SelectsOnRowClick = true, IsStriped = true, EmptyMessage = "选择左侧会话后显示包列表。" };
        table.Columns.Add(new DataTableColumn { Header = "包", Binding = new Binding(nameof(RowItem.Text)) });
        table.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItems.Count > 0 && e.SelectedItems[0] is RowItem item)
            {
                _ = host.RunSafeAsync(() => vm.InspectPacketAsync(item.Id));
            }
        };
        return table;
    }

    private static void AddLabeled(StackPanel panel, string label, Control control)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(control);
    }

    private static TKCode.Arc.Button CommandButton(string text, Func<Task> action, MainWindow host, Thickness? margin = null)
    {
        var button = new TKCode.Arc.Button
        {
            Content = text,
            Variant = ButtonVariant.Secondary,
            Margin = margin ?? new Thickness(0, 0, 4, 0),
        };
        button.Click += (_, _) => _ = host.RunSafeAsync(action);
        return button;
    }
}
