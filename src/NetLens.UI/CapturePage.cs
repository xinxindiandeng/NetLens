namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using TKCode.Arc;

/// <summary>实时抓包页：左参数（模式/网卡/应用/BPF/包上限）→ 右统计 + 包表 + 协议树详情。</summary>
internal static class CapturePage
{
    /// <summary>构建抓包页。</summary>
    public static Control Build(CaptureViewModel vm, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(vm);
        var mono = new FontFamily("Consolas");
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), Margin = new Thickness(8), DataContext = vm };

        var left = BuildParameters(vm);
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*,260"), Margin = new Thickness(8, 0, 0, 0) };
        var badges = BuildStatistics(vm);
        Grid.SetRow(badges, 0);
        right.Children.Add(badges);

        var table = BuildPacketTable(vm, host);
        Grid.SetRow(table, 1);
        right.Children.Add(table);

        var detail = new Textarea
        {
            Label = "协议树详情",
            IsReadOnly = true,
            FontFamily = mono,
            FontSize = 12,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        detail.Bind(TextBox.TextProperty, new Binding(nameof(CaptureViewModel.DetailText)));
        Grid.SetRow(detail, 2);
        right.Children.Add(detail);

        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        return root;
    }

    private static StackPanel BuildParameters(CaptureViewModel vm)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };

        var driver = new Badge { Tone = BadgeTone.Neutral };
        driver.Bind(ContentControl.ContentProperty, new Binding(nameof(CaptureViewModel.DriverText)));
        panel.Children.Add(driver);

        var mode = new Combobox { Label = "抓包模式", ItemsSource = vm.Modes, Placeholder = "网卡" };
        mode.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(CaptureViewModel.SelectedMode)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(mode);

        var iface = new Combobox { Label = "网卡", Placeholder = "选择要抓包的网卡", ItemsSource = vm.Interfaces };
        iface.TextSelector = item => item is NetworkInterfaceDto nic ? nic.Name : item?.ToString() ?? string.Empty;
        iface.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(CaptureViewModel.SelectedInterface)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(iface);

        var app = new Combobox { Label = "应用", Placeholder = "选择要抓包的应用", ItemsSource = vm.RunningApps };
        app.TextSelector = item => item is RunningAppDto running ? $"{running.Name}（PID {running.Pid}）" : item?.ToString() ?? string.Empty;
        app.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(CaptureViewModel.SelectedApp)) { Mode = BindingMode.TwoWay });
        app.Bind(Visual.IsVisibleProperty, new Binding(nameof(CaptureViewModel.IsAppMode)));
        panel.Children.Add(app);

        var filter = new Input { Label = "BPF 过滤（可空）", Placeholder = "例如 tcp port 80" };
        filter.Bind(TextBox.TextProperty, new Binding(nameof(CaptureViewModel.BpfFilter)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(filter);

        var maxPackets = new Input { Label = "包数上限（空表示不限）", Placeholder = "例如 500" };
        maxPackets.Bind(TextBox.TextProperty, new Binding(nameof(CaptureViewModel.MaxPacketsText)) { Mode = BindingMode.TwoWay });
        panel.Children.Add(maxPackets);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(new TKCode.Arc.Button
        {
            Content = "开始抓包",
            Variant = ButtonVariant.Primary,
            Command = vm.StartCommand,
            Margin = new Thickness(0, 0, 8, 0),
        });
        buttons.Children.Add(new TKCode.Arc.Button
        {
            Content = "停止",
            Variant = ButtonVariant.Secondary,
            Command = vm.StopCommand,
        });
        panel.Children.Add(buttons);
        return panel;
    }

    private static WrapPanel BuildStatistics(CaptureViewModel vm)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var stats = new Badge { Tone = BadgeTone.Info, Margin = new Thickness(0, 0, 8, 0) };
        stats.Bind(ContentControl.ContentProperty, new Binding(nameof(CaptureViewModel.StatisticsText)));
        panel.Children.Add(stats);
        var hint = new TextBlock
        {
            Text = "表格每 500ms 增量刷新；点一行看协议树",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.DimGray,
        };
        panel.Children.Add(hint);
        return panel;
    }

    private static Table BuildPacketTable(CaptureViewModel vm, MainWindow host)
    {
        var table = new Table
        {
            ItemsSource = vm.Packets,
            IsSelectable = true,
            SelectsOnRowClick = true,
            IsStriped = true,
            EmptyMessage = "还没有包：设置参数后点「开始抓包」。",
        };
        table.Columns.Add(new DataTableColumn { Header = "序号", Binding = new Binding(nameof(PacketRowDto.Sequence)), IsNumeric = true, Width = new GridLength(72) });
        table.Columns.Add(new DataTableColumn { Header = "时间", Binding = new Binding(nameof(PacketRowDto.Timestamp)) { StringFormat = "HH:mm:ss.fff" }, Width = new GridLength(104) });
        table.Columns.Add(new DataTableColumn { Header = "协议", Binding = new Binding(nameof(PacketRowDto.TopProtocol)), Width = new GridLength(84) });
        table.Columns.Add(new DataTableColumn { Header = "应用协议", Binding = new Binding(nameof(PacketRowDto.AppProtocol)), Width = new GridLength(92) });
        table.Columns.Add(new DataTableColumn { Header = "方向", Binding = new Binding(nameof(PacketRowDto.Direction)), Width = new GridLength(72) });
        table.Columns.Add(new DataTableColumn { Header = "长度", Binding = new Binding(nameof(PacketRowDto.CapturedLength)), IsNumeric = true, Width = new GridLength(72) });
        table.Columns.Add(new DataTableColumn { Header = "流", Binding = new Binding(nameof(PacketRowDto.Flow)) });
        table.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItems.Count > 0 && e.SelectedItems[0] is PacketRowDto row)
            {
                vm.SelectedPacket = row;
                _ = host.RunSafeAsync(() => vm.InspectSelectedAsync());
            }
        };
        return table;
    }
}
