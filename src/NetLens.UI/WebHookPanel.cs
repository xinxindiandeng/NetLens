namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Kernel.Contracts;

/// <summary>
/// WebHook 面板（UI 规范 §26.4.16）：接口地址校验、启动 / 停止、测试回调、接管域与让位规则展示、
/// 一键恢复内置规则、规则表增删启停排序与本地静态帮助。
/// </summary>
internal sealed class WebHookPanel
{
    private readonly MainWindow _host;
    private readonly WebHookViewModel _vm;
    private readonly TextBlock _stateTag;

    /// <summary>构建 WebHook 面板。</summary>
    /// <param name="host">宿主窗口（异常兜底）。</param>
    /// <param name="vm">视图模型。</param>
    public WebHookPanel(MainWindow host, WebHookViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：服务控制 + 接管域 + 状态
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"), RowSpacing = 8, Width = 360 };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("share", 14, palette.Text));
        header.Children.Add(Ui.Text("WebHook", 12, palette.Text, FontWeight.SemiBold));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        left.Children.Add(header);

        var serviceCard = new StackPanel { Spacing = 6 };
        serviceCard.Children.Add(Ui.Text("接口地址（http / https）", 10.5, palette.Muted));
        var urlBox = Ui.Input(watermark: "https://example.com/hook", mono: true, height: 28);
        urlBox.Bind(TextBox.TextProperty, new Binding(nameof(WebHookViewModel.TargetUrl)) { Source = _vm, Mode = BindingMode.TwoWay });
        serviceCard.Children.Add(urlBox);

        var buttons = Ui.HStack(6);
        var startButton = Ui.Clickable(
            Ui.Text("启动服务", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(_vm.StartAsync),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        startButton.Bind(InputElement.IsEnabledProperty, new Binding(nameof(WebHookViewModel.CanStart)) { Source = _vm });
        buttons.Children.Add(startButton);
        var stopButton = Ui.Clickable(
            Ui.Text("停止服务", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.StopAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        stopButton.Bind(InputElement.IsEnabledProperty, new Binding(nameof(WebHookViewModel.CanStop)) { Source = _vm });
        buttons.Children.Add(stopButton);
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("测试回调", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.TestAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        buttons.Children.Add(Ui.Clickable(
            Ui.Text("决策测试", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.TestDecisionAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        serviceCard.Children.Add(buttons);

        var statsText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        statsText.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.StatsText)) { Source = _vm });
        serviceCard.Children.Add(statsText);
        var serviceCardControl = Ui.Card(serviceCard, new Thickness(10));
        Grid.SetRow(serviceCardControl, 1);
        left.Children.Add(serviceCardControl);

        var gateCard = new StackPanel { Spacing = 4 };
        gateCard.Children.Add(Ui.Text("接管域", 10.5, palette.Text, FontWeight.SemiBold));
        var ownerText = Ui.Text(string.Empty, 10.5, palette.Text, ellipsis: true);
        ownerText.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.OwnerText)) { Source = _vm });
        gateCard.Children.Add(ownerText);
        var yieldText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        yieldText.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.YieldRulesText)) { Source = _vm });
        gateCard.Children.Add(yieldText);
        var gateButtons = Ui.HStack(6);
        gateButtons.Children.Add(Ui.Clickable(
            Ui.Text("由 WebHook 接管", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.TakeOverAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        gateButtons.Children.Add(Ui.Clickable(
            Ui.Text("一键恢复内置规则", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.RestoreBuiltInAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        gateCard.Children.Add(gateButtons);
        var gateCardControl = Ui.Card(gateCard, new Thickness(10));
        Grid.SetRow(gateCardControl, 2);
        left.Children.Add(gateCardControl);

        var testCard = new StackPanel { Spacing = 6 };
        testCard.Children.Add(Ui.Text("测试回调结果", 10.5, palette.Text, FontWeight.SemiBold));
        var output = Ui.TextArea(readOnly: true);
        output.Height = 96;
        output.Bind(TextBox.TextProperty, new Binding(nameof(WebHookViewModel.TestOutput)) { Source = _vm });
        testCard.Children.Add(output);
        var testCardControl = Ui.Card(testCard, new Thickness(10));
        Grid.SetRow(testCardControl, 3);
        left.Children.Add(testCardControl);

        var status = new TextBlock
        {
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 5);
        left.Children.Add(status);

        // 右侧：规则表 + 规则编辑 + 帮助
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8 };
        var rulesCard = new StackPanel { Spacing = 6 };
        var rulesHeader = Ui.HStack(8);
        rulesHeader.Children.Add(Ui.Text("规则表（名称 / 匹配条件 / 启用 / 序号）", 11, palette.Text, FontWeight.SemiBold));
        var rulesSummary = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        rulesSummary.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.RulesSummary)) { Source = _vm });
        rulesHeader.Children.Add(rulesSummary);
        rulesCard.Children.Add(rulesHeader);

        var table = Ui.TableList(
            BuildRuleColumns(),
            _vm.Rules,
            onSelect: rule => _vm.SelectRule(rule),
            "无 WebHook 规则",
            "点击下方「新增规则」添加，或恢复默认规则。",
            28);
        table.Height = 170;
        rulesCard.Children.Add(table);

        var selectedText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        selectedText.Bind(TextBlock.TextProperty, new Binding(nameof(WebHookViewModel.SelectedRuleText)) { Source = _vm });
        rulesCard.Children.Add(selectedText);

        var editRow = Ui.HStack(6);
        var nameBox = Ui.Input(watermark: "规则名称", height: 26);
        nameBox.Width = 140;
        nameBox.Bind(TextBox.TextProperty, new Binding(nameof(WebHookViewModel.RuleName)) { Source = _vm, Mode = BindingMode.TwoWay });
        editRow.Children.Add(nameBox);
        var matchBox = Ui.Input(watermark: "匹配条件（如 http.response.code >= 500）", mono: true, height: 26);
        matchBox.Bind(TextBox.TextProperty, new Binding(nameof(WebHookViewModel.RuleMatch)) { Source = _vm, Mode = BindingMode.TwoWay });
        editRow.Children.Add(matchBox);
        editRow.Children.Add(SmallButton("新增规则", () => _host.RunSafeAsync(_vm.AddRuleAsync)));
        rulesCard.Children.Add(editRow);

        var ruleButtons = Ui.HStack(6);
        ruleButtons.Children.Add(SmallButton("启用 / 停用", () => _host.RunSafeAsync(_vm.ToggleRuleAsync)));
        ruleButtons.Children.Add(SmallButton("上移", () => _host.RunSafeAsync(() => _vm.MoveRuleAsync(-1))));
        ruleButtons.Children.Add(SmallButton("下移", () => _host.RunSafeAsync(() => _vm.MoveRuleAsync(1))));
        ruleButtons.Children.Add(SmallButton("删除", () => _host.RunSafeAsync(_vm.RemoveRuleAsync)));
        ruleButtons.Children.Add(SmallButton("恢复默认规则", () => _host.RunSafeAsync(_vm.RestoreDefaultRulesAsync)));
        rulesCard.Children.Add(ruleButtons);
        right.Children.Add(Ui.Card(rulesCard, new Thickness(10)));

        var help = new StackPanel { Spacing = 4 };
        help.Children.Add(Ui.Text("帮助（功能 / 示例，本地静态内容）", 11, palette.Text, FontWeight.SemiBold));
        help.Children.Add(Ui.Text(_vm.HelpText, 10, palette.Muted));
        var helpCard = Ui.Card(help, new Thickness(10));
        Grid.SetRow(helpCard, 2);
        right.Children.Add(helpCard);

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

    /// <summary>切到本面板时调用：重新读取 WebHook 状态与规则。</summary>
    public void Activate()
    {
        UpdateState();
        _ = _host.RunSafeAsync(_vm.RefreshAsync);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WebHookViewModel.StateText))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        _stateTag.Text = _vm.StateText;
        _stateTag.Foreground = _vm.IsRunning ? palette.OkFg : palette.Muted;
    }

    private Border SmallButton(string text, Func<Task> action)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(text, 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(action),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3));
    }

    private static IReadOnlyList<UiColumn<AutomationRule>> BuildRuleColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<AutomationRule>("序号", new GridLength(42), rule => Ui.Text(rule.Order.ToString(), 10.5, palette.Muted, mono: true)),
            new UiColumn<AutomationRule>("名称", new GridLength(150), rule => Ui.Text(rule.Name, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<AutomationRule>("匹配条件", new GridLength(1, GridUnitType.Star), rule => Ui.Text(rule.Match, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<AutomationRule>("启用", new GridLength(52), rule => Ui.Text(rule.Enabled ? "启用" : "停用", 10, rule.Enabled ? palette.OkFg : palette.Muted)),
        ];
    }
}
