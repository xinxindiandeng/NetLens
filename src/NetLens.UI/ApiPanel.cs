namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Services.LocalServices;
using NetLens.UI.Services;

/// <summary>
/// 本地 API 面板（UI 规范 §26.4.15）：端口 / 仅回环 / 启停、Token（新 Token 仅显示一次）、
/// 端点目录、示例代码（Python / C#）与最近 50 条请求日志（不记载荷与 Token）。
/// </summary>
internal sealed class ApiPanel
{
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly ApiViewModel _vm;
    private readonly TextBlock _stateTag;
    private readonly TextBlock _tokenStatus;
    private readonly TextBox _tokenBox;
    private readonly Border _startButton;
    private readonly Border _stopButton;

    /// <summary>构建本地 API 面板。</summary>
    /// <param name="host">宿主窗口（复制 / 确认框 / 异常兜底）。</param>
    /// <param name="ui">界面服务（确认框）。</param>
    /// <param name="vm">本地 API 视图模型。</param>
    public ApiPanel(MainWindow host, UiServices ui, ApiViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _ui = ui;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：控制 + Token
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8, Width = 300 };
        var controlCard = Ui.Card(BuildControl(out _stateTag, out _tokenStatus, out _tokenBox, out _startButton, out _stopButton), new Thickness(10));
        left.Children.Add(controlCard);

        var tokenCard = Ui.Card(BuildTokenCard(_tokenStatus, _tokenBox), new Thickness(10));
        Grid.SetRow(tokenCard, 1);
        left.Children.Add(tokenCard);

        var status = new TextBlock
        {
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(ApiViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 2);
        left.Children.Add(status);

        // 右侧：端点目录 + 示例 + 请求日志
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 8 };
        var endpointsTitle = Ui.HStack(8);
        endpointsTitle.Children.Add(Ui.Text("接口目录", 11, palette.Text, FontWeight.SemiBold));
        endpointsTitle.Children.Add(Ui.Text("只读 GET 端点；启用 Token 后需带 Authorization: Bearer <token>", 10, palette.Muted, ellipsis: true));
        right.Children.Add(endpointsTitle);
        var endpoints = Ui.TableList(
            BuildEndpointColumns(),
            _vm.Endpoints,
            onSelect: null,
            "无端点",
            "本地 API 端点目录为空。",
            28);
        endpoints.MaxHeight = 110;
        Grid.SetRow(endpoints, 1);
        right.Children.Add(endpoints);

        var exampleStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        var exampleHeader = Ui.HStack(6);
        exampleHeader.Children.Add(Ui.Text("示例代码", 11, palette.Text, FontWeight.SemiBold));
        exampleHeader.Children.Add(Ui.Clickable(
            Ui.Text("Python", 10, palette.AccentText),
            () => _vm.Language = "python",
            radius: 999,
            padding: new Thickness(8, 2, 8, 2)));
        exampleHeader.Children.Add(Ui.Clickable(
            Ui.Text("C#", 10, palette.AccentText),
            () => _vm.Language = "csharp",
            radius: 999,
            padding: new Thickness(8, 2, 8, 2)));
        exampleHeader.Children.Add(Ui.Clickable(
            Ui.Text("复制示例", 10, palette.Muted),
            () => _ = _host.RunSafeAsync(CopyExampleAsync),
            radius: 4,
            padding: new Thickness(8, 2, 8, 2)));
        exampleStack.Children.Add(exampleHeader);
        var example = Ui.TextArea(readOnly: true);
        example.Height = 118;
        example.Bind(TextBox.TextProperty, new Binding(nameof(ApiViewModel.Example)) { Source = _vm });
        Grid.SetRow(example, 1);
        exampleStack.Children.Add(example);
        Grid.SetRow(exampleStack, 2);
        right.Children.Add(exampleStack);

        var logStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        var logHeader = Ui.HStack(8);
        logHeader.Children.Add(Ui.Text("请求日志（最近 50 条，不记载荷与 Token）", 11, palette.Text, FontWeight.SemiBold));
        logHeader.Children.Add(Ui.Clickable(
            Ui.Text("刷新日志", 10, palette.Muted),
            _vm.RefreshLogs,
            radius: 4,
            padding: new Thickness(8, 2, 8, 2)));
        logStack.Children.Add(logHeader);
        var logs = Ui.TableList(
            BuildLogColumns(),
            _vm.Logs,
            onSelect: null,
            "暂无请求",
            "启动服务并请求任一端点后，这里会显示时间、方法、路径、状态码与耗时。",
            26);
        Grid.SetRow(logs, 1);
        logStack.Children.Add(logs);
        Grid.SetRow(logStack, 3);
        right.Children.Add(logStack);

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

    /// <summary>切到本面板时调用：刷新运行态、日志与示例。</summary>
    public void Activate()
    {
        _vm.Refresh();
        UpdateState();
    }

    private StackPanel BuildControl(
        out TextBlock stateTag,
        out TextBlock tokenStatus,
        out TextBox tokenBox,
        out Border startButton,
        out Border stopButton)
    {
        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 8 };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("gear", 14, palette.Text));
        header.Children.Add(Ui.Text("本地 API 服务", 12, palette.Text, FontWeight.SemiBold));
        stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(stateTag);
        stack.Children.Add(header);

        var portRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        var portLabel = Ui.Text("端口", 10.5, palette.Muted);
        portLabel.VerticalAlignment = VerticalAlignment.Center;
        portRow.Children.Add(portLabel);
        var portInput = Ui.Input(watermark: "1024–65535", mono: true);
        portInput.Bind(TextBox.TextProperty, new Binding(nameof(ApiViewModel.PortText)) { Source = _vm, Mode = BindingMode.TwoWay });
        Grid.SetColumn(portInput, 1);
        portRow.Children.Add(portInput);
        stack.Children.Add(portRow);

        var loopback = new CheckBox
        {
            Content = Ui.Text("仅回环（127.0.0.1，默认开）", 10.5, palette.Text),
            IsChecked = true,
        };
        loopback.IsCheckedChanged += (_, _) => _vm.LoopbackOnly = loopback.IsChecked == true;
        stack.Children.Add(loopback);

        var buttons = Ui.HStack(6);
        startButton = Ui.Clickable(
            Ui.Text("启动服务", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(StartAsync),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(startButton);
        stopButton = Ui.Clickable(
            Ui.Text("停止服务", 10.5, palette.Text),
            _vm.Stop,
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        buttons.Children.Add(stopButton);
        stack.Children.Add(buttons);

        tokenStatus = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        tokenBox = Ui.Input(mono: true, watermark: "新 Token 仅显示一次");
        tokenBox.IsReadOnly = true;
        tokenBox.Bind(TextBox.TextProperty, new Binding(nameof(ApiViewModel.TokenText)) { Source = _vm });
        return stack;
    }

    private StackPanel BuildTokenCard(TextBlock tokenStatus, TextBox tokenBox)
    {
        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(Ui.Text("API Token", 11, palette.Text, FontWeight.SemiBold));
        stack.Children.Add(tokenStatus);
        var buttons = Ui.HStack(6);
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("生成 / 重置", 10.5, palette.Text),
            _vm.GenerateToken,
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("复制", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(CopyTokenAsync),
            radius: 4,
            padding: new Thickness(8, 3, 8, 3)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("清除", 10.5, palette.Muted),
            _vm.ClearToken,
            radius: 4,
            padding: new Thickness(8, 3, 8, 3)));
        stack.Children.Add(buttons);
        stack.Children.Add(tokenBox);
        stack.Children.Add(Ui.Text("Token 只保存在本次进程内存（不落盘、不写日志），重启后失效。", 9.5, palette.Muted, ellipsis: false));
        return stack;
    }

    private async Task StartAsync()
    {
        if (!_vm.LoopbackOnly)
        {
            var confirmed = await _ui.Dialogs.ConfirmAsync(
                "关闭「仅回环」",
                "关闭「仅回环」后本地 API 会监听所有网卡，同一局域网内的其他设备都可能读取端点。确定继续？",
                "确认并启动",
                "取消").ConfigureAwait(true);
            if (!confirmed)
            {
                _vm.ReportStatus("已取消：未关闭「仅回环」，未启动服务。");
                return;
            }

            _vm.Start(confirmNonLoopback: true);
            return;
        }

        _vm.Start();
    }

    private Task CopyExampleAsync()
    {
        if (string.IsNullOrEmpty(_vm.Example))
        {
            _vm.ReportStatus("没有可复制的示例。");
            return Task.CompletedTask;
        }

        _vm.ReportStatus("已复制示例代码");
        return _host.CopyAsync(_vm.Example);
    }

    private Task CopyTokenAsync()
    {
        if (string.IsNullOrEmpty(_vm.TokenText))
        {
            _vm.ReportStatus("没有可复制的 Token（Token 仅生成后显示一次）。");
            return Task.CompletedTask;
        }

        _vm.ReportStatus("已复制 Token");
        return _host.CopyAsync(_vm.TokenText);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ApiViewModel.IsRunning) or nameof(ApiViewModel.HasToken) or nameof(ApiViewModel.HasTokenText) or nameof(ApiViewModel.Language))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        _stateTag.Text = _vm.IsRunning ? "运行中" : "已停止";
        _stateTag.Foreground = _vm.IsRunning ? palette.OkFg : palette.Muted;
        _tokenStatus.Text = _vm.HasToken ? "已设置 Token（请求需要鉴权）" : "未设置 Token（所有回环请求可直接访问）";
        _tokenBox.IsVisible = _vm.HasTokenText;
        _startButton.Opacity = _vm.CanStart ? 1 : 0.45;
        _stopButton.Opacity = _vm.CanStop ? 1 : 0.45;
    }

    private static IReadOnlyList<UiColumn<ApiEndpointInfo>> BuildEndpointColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<ApiEndpointInfo>("方法", new GridLength(48), endpoint => Ui.Text(endpoint.Method, 10, palette.OkFg, mono: true)),
            new UiColumn<ApiEndpointInfo>("路径", new GridLength(170), endpoint => Ui.Text(endpoint.Path, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<ApiEndpointInfo>("说明", new GridLength(1, GridUnitType.Star), endpoint => Ui.Text(endpoint.Summary, 10.5, palette.Muted, ellipsis: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<ApiRequestLogEntry>> BuildLogColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<ApiRequestLogEntry>("时间", new GridLength(72), entry => Ui.Text(entry.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<ApiRequestLogEntry>("方法", new GridLength(48), entry => Ui.Text(entry.Method, 10, palette.Muted, mono: true)),
            new UiColumn<ApiRequestLogEntry>("路径", new GridLength(1, GridUnitType.Star), entry => Ui.Text(entry.Path, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<ApiRequestLogEntry>("状态", new GridLength(52), entry => Ui.Text(entry.StatusCode.ToString(CultureInfo.InvariantCulture), 10, entry.StatusCode < 400 ? palette.OkFg : palette.Muted, mono: true)),
            new UiColumn<ApiRequestLogEntry>("耗时", new GridLength(68), entry => Ui.Text($"{entry.ElapsedMs.ToString("0.#", CultureInfo.InvariantCulture)} ms", 10, palette.Muted, mono: true)),
        ];
    }
}
