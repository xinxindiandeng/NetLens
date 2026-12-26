namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Services.LocalServices;

/// <summary>
/// 本地 MCP 面板（UI 规范 §26.4.18）：启停 JSON-RPC 服务、连接地址、<c>mcp.json</c> 配置片段（复制，不改 IDE 配置）、
/// 只读工具清单与本地帮助说明；只监听回环、不联网。
/// </summary>
internal sealed class McpPanel
{
    private readonly MainWindow _host;
    private readonly McpViewModel _vm;
    private readonly TextBlock _stateTag;
    private readonly Border _startButton;
    private readonly Border _stopButton;

    /// <summary>构建 MCP 面板。</summary>
    /// <param name="host">宿主窗口（复制 / 异常兜底）。</param>
    /// <param name="vm">MCP 视图模型。</param>
    public McpPanel(MainWindow host, McpViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：服务控制 + 连接信息
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8, Width = 300 };
        var stack = new StackPanel { Spacing = 8 };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("cube", 14, palette.Text));
        header.Children.Add(Ui.Text("本地 MCP 服务", 12, palette.Text, FontWeight.SemiBold));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        stack.Children.Add(header);

        var portRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        var portLabel = Ui.Text("端口", 10.5, palette.Muted);
        portLabel.VerticalAlignment = VerticalAlignment.Center;
        portRow.Children.Add(portLabel);
        var portInput = Ui.Input(watermark: "1024–65535", mono: true);
        portInput.Bind(TextBox.TextProperty, new Binding(nameof(McpViewModel.PortText)) { Source = _vm, Mode = BindingMode.TwoWay });
        Grid.SetColumn(portInput, 1);
        portRow.Children.Add(portInput);
        stack.Children.Add(portRow);

        var buttons = Ui.HStack(6);
        _startButton = Ui.Clickable(
            Ui.Text("启动服务", 10.5, palette.AccentFg, FontWeight.SemiBold),
            _vm.Start,
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(_startButton);
        _stopButton = Ui.Clickable(
            Ui.Text("停止服务", 10.5, palette.Text),
            _vm.Stop,
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(_stopButton);
        stack.Children.Add(buttons);

        stack.Children.Add(Ui.Text("连接地址（POST JSON-RPC）", 10, palette.Muted));
        var connection = Ui.Text(string.Empty, 10.5, palette.Text, mono: true, ellipsis: true);
        connection.Bind(TextBlock.TextProperty, new Binding(nameof(McpViewModel.ConnectionText)) { Source = _vm });
        stack.Children.Add(connection);
        left.Children.Add(Ui.Card(stack, new Thickness(10)));

        var status = new TextBlock
        {
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(McpViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 1);
        left.Children.Add(status);

        // 右侧：工具清单 + 配置片段 + 帮助
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 8 };
        var toolsTitle = Ui.HStack(8);
        toolsTitle.Children.Add(Ui.Text("工具清单", 11, palette.Text, FontWeight.SemiBold));
        toolsTitle.Children.Add(Ui.Text("只读工具（健康检查 / 工具箱目录 / 执行工具箱本地计算）", 10, palette.Muted, ellipsis: true));
        right.Children.Add(toolsTitle);
        var tools = Ui.TableList(
            BuildToolColumns(),
            _vm.Tools,
            onSelect: null,
            "无工具",
            "内置只读工具清单为空。",
            28);
        tools.MaxHeight = 110;
        Grid.SetRow(tools, 1);
        right.Children.Add(tools);

        var configStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        var configHeader = Ui.HStack(8);
        configHeader.Children.Add(Ui.Text("mcp.json 配置片段", 11, palette.Text, FontWeight.SemiBold));
        configHeader.Children.Add(Ui.Clickable(
            Ui.Text("复制配置", 10, palette.Muted),
            () => _ = _host.RunSafeAsync(CopyConfigAsync),
            radius: 4,
            padding: new Thickness(8, 2, 8, 2)));
        configHeader.Children.Add(Ui.Text("只生成片段，不直接修改 IDE / 客户端配置", 10, palette.Muted, ellipsis: true));
        configStack.Children.Add(configHeader);
        var config = Ui.TextArea(readOnly: true);
        config.Height = 118;
        config.Bind(TextBox.TextProperty, new Binding(nameof(McpViewModel.ConfigJson)) { Source = _vm });
        Grid.SetRow(config, 1);
        configStack.Children.Add(config);
        Grid.SetRow(configStack, 2);
        right.Children.Add(configStack);

        var helpStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        helpStack.Children.Add(Ui.Text("帮助与说明", 11, palette.Text, FontWeight.SemiBold));
        var help = Ui.TextArea(readOnly: true);
        help.Bind(TextBox.TextProperty, new Binding(nameof(McpViewModel.HelpText)) { Source = _vm });
        Grid.SetRow(help, 1);
        helpStack.Children.Add(help);
        Grid.SetRow(helpStack, 3);
        right.Children.Add(helpStack);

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

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>切到本面板时调用：刷新运行态与配置片段。</summary>
    public void Activate()
    {
        _vm.Refresh();
        UpdateState();
    }

    private Task CopyConfigAsync()
    {
        if (string.IsNullOrEmpty(_vm.ConfigJson))
        {
            _vm.ReportStatus("没有可复制的配置片段。");
            return Task.CompletedTask;
        }

        _vm.ReportStatus("已复制 mcp.json 配置片段");
        return _host.CopyAsync(_vm.ConfigJson);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(McpViewModel.IsRunning) or nameof(McpViewModel.ConnectionText))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        _stateTag.Text = _vm.IsRunning ? "运行中" : "已停止";
        _stateTag.Foreground = _vm.IsRunning ? palette.OkFg : palette.Muted;
        _startButton.Opacity = _vm.CanStart ? 1 : 0.45;
        _stopButton.Opacity = _vm.CanStop ? 1 : 0.45;
    }

    private static IReadOnlyList<UiColumn<McpToolInfo>> BuildToolColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<McpToolInfo>("工具", new GridLength(150), tool => Ui.Text(tool.Name, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<McpToolInfo>("说明", new GridLength(1, GridUnitType.Star), tool => Ui.Text(tool.Description, 10.5, palette.Muted, ellipsis: true)),
        ];
    }
}
