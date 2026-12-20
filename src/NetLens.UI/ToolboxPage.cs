namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using NetLens.Application.Dto;
using TKCode.Arc;

/// <summary>工具箱页：左工具清单（规划中灰显说明）→ 中输入 → 右输出，可带入当前包 Hex。</summary>
internal static class ToolboxPage
{
    /// <summary>构建工具箱页。</summary>
    public static Control Build(ShellViewModel shell, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var vm = shell.Toolbox;
        var mono = new FontFamily("Consolas");
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), Margin = new Thickness(8), DataContext = vm };

        var tools = new Table
        {
            ItemsSource = vm.Tools,
            IsSelectable = true,
            Caption = "协议工具",
            EmptyMessage = "工具清单加载中…",
        };
        tools.Columns.Add(new DataTableColumn { Header = "工具", Binding = new Binding(nameof(ProtocolToolDto.Name)), Width = new GridLength(150) });
        tools.Columns.Add(new DataTableColumn { Header = "分组", Binding = new Binding(nameof(ProtocolToolDto.Family)), Width = new GridLength(78) });
        tools.Columns.Add(new DataTableColumn { Header = "状态", ValueSelector = item => item is ProtocolToolDto tool ? (tool.Implemented ? "可执行" : "规划中") : string.Empty, Width = new GridLength(78) });
        tools.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItems.Count > 0 && e.SelectedItems[0] is ProtocolToolDto tool)
            {
                vm.SelectedTool = tool;
            }
        };
        Grid.SetColumn(tools, 0);
        root.Children.Add(tools);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,180,Auto,*"), Margin = new Thickness(8, 0, 0, 0) };

        var header = new WrapPanel();
        header.Children.Add(new Badge { Content = "工具状态", Tone = BadgeTone.Neutral, Margin = new Thickness(0, 0, 8, 0) });
        var state = new Badge { Tone = BadgeTone.Info };
        state.Bind(ContentControl.ContentProperty, new Binding(nameof(ToolboxViewModel.SelectedToolState)));
        header.Children.Add(state);
        Grid.SetRow(header, 0);
        right.Children.Add(header);

        var input = new Textarea { Label = "输入", Placeholder = "Hex 或文本，按工具语义解释", FontFamily = mono, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        input.Bind(TextBox.TextProperty, new Binding(nameof(ToolboxViewModel.Input)) { Mode = BindingMode.TwoWay });
        input.Bind(FieldTextBox.LabelProperty, new Binding(nameof(ToolboxViewModel.InputHint)));
        Grid.SetRow(input, 1);
        right.Children.Add(input);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        buttons.Children.Add(new TKCode.Arc.Button
        {
            Content = "执行",
            Variant = ButtonVariant.Primary,
            Command = vm.RunCommand,
            Margin = new Thickness(0, 0, 8, 0),
        });
        var takePacket = new TKCode.Arc.Button { Content = "带入当前包", Variant = ButtonVariant.Secondary, Margin = new Thickness(0, 0, 8, 0) };
        takePacket.Click += (_, _) => _ = host.RunSafeAsync(() => vm.LoadPacketHexAsync(shell.Library.CurrentPacketId ?? 0));
        buttons.Children.Add(takePacket);
        var copy = new TKCode.Arc.Button { Content = "复制输出", Variant = ButtonVariant.Ghost };
        copy.Click += (_, _) => _ = host.RunSafeAsync(() => host.CopyAsync(vm.Output));
        buttons.Children.Add(copy);
        Grid.SetRow(buttons, 2);
        right.Children.Add(buttons);

        var output = new Textarea { Label = "输出", IsReadOnly = true, FontFamily = mono, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        output.Bind(TextBox.TextProperty, new Binding(nameof(ToolboxViewModel.Output)));
        Grid.SetRow(output, 3);
        right.Children.Add(output);

        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        return root;
    }
}
