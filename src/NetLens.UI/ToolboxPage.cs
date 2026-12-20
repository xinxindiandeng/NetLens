namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;

/// <summary>
/// 协议工具箱页（TUL-1001）：左工具清单（规划中灰显）→ 中输入 → 右输出，可带入当前包 Hex。
/// 保留 <see cref="ToolboxViewModel"/> 的全部既有行为，换成原型风格的三段布局。
/// </summary>
internal sealed class ToolboxPage
{
    private readonly ShellViewModel _shell;
    private readonly ToolboxViewModel _vm;
    private readonly MainWindow _host;
    private readonly Border _runButton;
    private readonly TextBlock _stateTag;
    private readonly TextBlock _inputLabel;
    private readonly TextBlock _outputLabel;

    /// <summary>构建协议工具箱页。</summary>
    /// <param name="shell">外壳视图模型（带入当前包时读取资料库当前包）。</param>
    /// <param name="host">宿主窗口。</param>
    public ToolboxPage(ShellViewModel shell, MainWindow host)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(host);
        _shell = shell;
        _vm = shell.Toolbox;
        _host = host;
        var palette = Ui.P;

        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        var leftHeader = Ui.HStack(8);
        leftHeader.Children.Add(Ui.Icon("sliders", 14, palette.Text));
        leftHeader.Children.Add(Ui.Text("协议工具", 12, palette.Text, FontWeight.SemiBold));
        leftHeader.Margin = new Thickness(0, 0, 0, 8);
        left.Children.Add(leftHeader);
        var tools = Ui.TableList(
            BuildToolColumns(),
            _vm.Tools,
            tool => _vm.SelectedTool = tool,
            "工具清单加载中…",
            "工具箱按协议分组列出可执行的解析 / 校验工具。",
            28);
        Grid.SetRow(tools, 1);
        left.Children.Add(tools);
        left.Width = 330;

        // 右侧：工具状态 + 输入 + 操作 + 输出
        var right = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,170,Auto,*"),
            RowSpacing = 8,
        };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Tag("工具状态", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        right.Children.Add(header);

        var inputStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _inputLabel = Ui.Text("输入", 10.5, palette.Muted, FontWeight.SemiBold);
        inputStack.Children.Add(_inputLabel);
        var input = Ui.TextArea("Hex 或文本，按工具语义解释");
        input.Bind(TextBox.TextProperty, new Binding(nameof(ToolboxViewModel.Input)) { Source = _vm, Mode = BindingMode.TwoWay });
        Grid.SetRow(input, 1);
        inputStack.Children.Add(input);
        Grid.SetRow(inputStack, 1);
        right.Children.Add(inputStack);

        var buttons = Ui.HStack(6);
        _runButton = Ui.Clickable(
            Ui.Text("执行", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.RunAsync()),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(_runButton);
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("带入当前包", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.LoadPacketHexAsync(_shell.Library.CurrentPacketId ?? 0)),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("复制输出", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _host.CopyAsync(_vm.Output)),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        Grid.SetRow(buttons, 2);
        right.Children.Add(buttons);

        var outputStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        _outputLabel = Ui.Text("输出", 10.5, palette.Muted, FontWeight.SemiBold);
        outputStack.Children.Add(_outputLabel);
        var output = Ui.TextArea("执行结果", readOnly: true);
        output.Bind(TextBox.TextProperty, new Binding(nameof(ToolboxViewModel.Output)) { Source = _vm });
        Grid.SetRow(output, 1);
        outputStack.Children.Add(output);
        Grid.SetRow(outputStack, 3);
        right.Children.Add(outputStack);

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(left);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        Root = root;

        _vm.PropertyChanged += OnVmChanged;
        UpdateState();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    private static IReadOnlyList<UiColumn<ProtocolToolDto>> BuildToolColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<ProtocolToolDto>("工具", new GridLength(1, GridUnitType.Star), tool => Ui.Text(tool.Name, 11, palette.Text, ellipsis: true)),
            new UiColumn<ProtocolToolDto>("分组", new GridLength(74), tool => Ui.Text(tool.Family, 10.5, palette.Muted, ellipsis: true)),
            new UiColumn<ProtocolToolDto>("状态", new GridLength(58), tool => Ui.ProtoTag(tool.Implemented ? "可执行" : "规划中", tool.Implemented ? "dec" : "unknown")),
        ];
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolboxViewModel.SelectedTool) or nameof(ToolboxViewModel.CanRun) or nameof(ToolboxViewModel.InputHint) or nameof(ToolboxViewModel.SelectedToolState))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        var state = _vm.SelectedToolState;
        _stateTag.Text = state;
        _stateTag.Foreground = _vm.CanRun ? palette.OkFg : palette.Muted;
        _inputLabel.Text = $"输入 · {_vm.InputHint}";
        _outputLabel.Text = _vm.SelectedTool is { } tool
            ? $"输出 · {tool.Name}（{(tool.Implemented ? "可执行" : "规划中")}）"
            : "输出";
        _runButton.Opacity = _vm.CanRun ? 1 : 0.45;
    }
}
