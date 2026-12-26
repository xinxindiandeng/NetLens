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
/// 转发器面板（UI 规范 §26.4.17）：启停、并发数（1–16）与队列上限（≤100000）校验保存、目标地址与测试转发、
/// 规则表增删启停排序 / 导入导出 / 全选批量操作、丢弃计数只读展示与本地静态帮助。
/// </summary>
internal sealed class ForwarderPanel
{
    private readonly MainWindow _host;
    private readonly ForwarderViewModel _vm;
    private readonly TextBlock _stateTag;
    private readonly CheckBox _allCheck;

    /// <summary>构建转发器面板。</summary>
    /// <param name="host">宿主窗口（异常兜底）。</param>
    /// <param name="vm">视图模型。</param>
    public ForwarderPanel(MainWindow host, ForwarderViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：配置 + 预算 + 计数 + 状态
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"), RowSpacing = 8, Width = 380 };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("send", 14, palette.Text));
        header.Children.Add(Ui.Text("转发器", 12, palette.Text, FontWeight.SemiBold));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        left.Children.Add(header);

        var configCard = new StackPanel { Spacing = 6 };
        configCard.Children.Add(Ui.Text("转发目标地址（http / https）", 10.5, palette.Muted));
        var urlBox = Ui.Input(watermark: "https://example.com/forward", mono: true, height: 28);
        urlBox.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.TargetUrl)) { Source = _vm, Mode = BindingMode.TwoWay });
        configCard.Children.Add(urlBox);

        var budgetRow = Ui.HStack(8);
        budgetRow.Children.Add(FieldRow("并发数", out var concurrencyBox, 52));
        concurrencyBox.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.ConcurrencyText)) { Source = _vm, Mode = BindingMode.TwoWay });
        budgetRow.Children.Add(FieldRow("队列上限", out var queueBox, 52));
        queueBox.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.QueueCapacityText)) { Source = _vm, Mode = BindingMode.TwoWay });
        configCard.Children.Add(budgetRow);

        var buttons = Ui.HStack(6);
        var startButton = Ui.Clickable(
            Ui.Text("启用转发器", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(_vm.StartAsync),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        startButton.Bind(InputElement.IsEnabledProperty, new Binding(nameof(ForwarderViewModel.CanStart)) { Source = _vm });
        buttons.Children.Add(startButton);
        var stopButton = Ui.Clickable(
            Ui.Text("停止转发器", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(_vm.StopAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        stopButton.Bind(InputElement.IsEnabledProperty, new Binding(nameof(ForwarderViewModel.CanStop)) { Source = _vm });
        buttons.Children.Add(stopButton);
        buttons.Children.Add(SmallButton("测试转发", () => _host.RunSafeAsync(_vm.TestAsync)));
        configCard.Children.Add(buttons);

        var saveRow = Ui.HStack(6);
        saveRow.Children.Add(SmallButton("保存配置", () => _host.RunSafeAsync(_vm.SaveSettingsAsync)));
        saveRow.Children.Add(Ui.Text("并发 1–16 · 队列上限 ≤100000 · 原子写，失败保留旧值", 10, palette.Muted, ellipsis: true));
        configCard.Children.Add(saveRow);
        var configCardControl = Ui.Card(configCard, new Thickness(10));
        Grid.SetRow(configCardControl, 1);
        left.Children.Add(configCardControl);

        var statsCard = new StackPanel { Spacing = 4 };
        statsCard.Children.Add(Ui.Text("运行计数（只读）", 10.5, palette.Text, FontWeight.SemiBold));
        var statsText = Ui.Text(string.Empty, 10.5, palette.Text, ellipsis: true);
        statsText.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.StatsText)) { Source = _vm });
        statsCard.Children.Add(statsText);
        var droppedText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        droppedText.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.DroppedText)) { Source = _vm });
        statsCard.Children.Add(droppedText);
        var ownerText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        ownerText.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.OwnerText)) { Source = _vm });
        statsCard.Children.Add(ownerText);
        var statsCardControl = Ui.Card(statsCard, new Thickness(10));
        Grid.SetRow(statsCardControl, 2);
        left.Children.Add(statsCardControl);

        var testCard = new StackPanel { Spacing = 6 };
        testCard.Children.Add(Ui.Text("测试转发结果", 10.5, palette.Text, FontWeight.SemiBold));
        var output = Ui.TextArea(readOnly: true);
        output.Height = 90;
        output.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.TestOutput)) { Source = _vm });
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
        status.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 5);
        left.Children.Add(status);

        // 右侧：规则表 + 编辑 + 导入导出 + 帮助
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8 };
        var rulesCard = new StackPanel { Spacing = 6 };
        var rulesHeader = Ui.HStack(8);
        rulesHeader.Children.Add(Ui.Text("规则表（名称 / 匹配条件 / 启用 / 序号）", 11, palette.Text, FontWeight.SemiBold));
        _allCheck = new CheckBox { Content = "全选 / 全不选", FontSize = 10.5, Foreground = palette.Text, IsChecked = false };
        _allCheck.IsCheckedChanged += (_, _) => _vm.AllSelected = _allCheck.IsChecked == true;
        rulesHeader.Children.Add(_allCheck);
        var rulesSummary = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        rulesSummary.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.RulesSummary)) { Source = _vm });
        rulesHeader.Children.Add(rulesSummary);
        rulesCard.Children.Add(rulesHeader);

        var table = Ui.TableList(
            BuildRuleColumns(),
            _vm.Rules,
            onSelect: rule => _vm.SelectRule(rule),
            "无转发器规则",
            "点击下方「新增规则」添加，或恢复默认规则。",
            28);
        table.Height = 160;
        rulesCard.Children.Add(table);

        var selectedText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        selectedText.Bind(TextBlock.TextProperty, new Binding(nameof(ForwarderViewModel.SelectedRuleText)) { Source = _vm });
        rulesCard.Children.Add(selectedText);

        var editRow = Ui.HStack(6);
        var nameBox = Ui.Input(watermark: "规则名称", height: 26);
        nameBox.Width = 140;
        nameBox.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.RuleName)) { Source = _vm, Mode = BindingMode.TwoWay });
        editRow.Children.Add(nameBox);
        var matchBox = Ui.Input(watermark: "匹配条件（如 http / dns）", mono: true, height: 26);
        matchBox.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.RuleMatch)) { Source = _vm, Mode = BindingMode.TwoWay });
        editRow.Children.Add(matchBox);
        editRow.Children.Add(SmallButton("新增规则", () => _host.RunSafeAsync(_vm.AddRuleAsync)));
        rulesCard.Children.Add(editRow);

        var ruleButtons = Ui.HStack(6);
        ruleButtons.Children.Add(SmallButton("启用 / 停用", () => _host.RunSafeAsync(_vm.ToggleRuleAsync)));
        ruleButtons.Children.Add(SmallButton("上移", () => _host.RunSafeAsync(() => _vm.MoveRuleAsync(-1))));
        ruleButtons.Children.Add(SmallButton("下移", () => _host.RunSafeAsync(() => _vm.MoveRuleAsync(1))));
        ruleButtons.Children.Add(SmallButton("删除", () => _host.RunSafeAsync(_vm.RemoveRuleAsync)));
        rulesCard.Children.Add(ruleButtons);

        var batchButtons = Ui.HStack(6);
        batchButtons.Children.Add(SmallButton("批量启用", () => _host.RunSafeAsync(() => _vm.SetCheckedEnabledAsync(true))));
        batchButtons.Children.Add(SmallButton("批量停用", () => _host.RunSafeAsync(() => _vm.SetCheckedEnabledAsync(false))));
        batchButtons.Children.Add(SmallButton("批量删除", () => _host.RunSafeAsync(_vm.RemoveCheckedAsync)));
        batchButtons.Children.Add(SmallButton("导出 JSON", () => _host.RunSafeAsync(_vm.ExportRulesAsync)));
        batchButtons.Children.Add(SmallButton("导入 JSON", () => _host.RunSafeAsync(_vm.ImportRulesAsync)));
        batchButtons.Children.Add(SmallButton("恢复默认规则", () => _host.RunSafeAsync(_vm.RestoreDefaultRulesAsync)));
        rulesCard.Children.Add(batchButtons);

        var jsonArea = Ui.TextArea(watermark: "规则 JSON（导出结果 / 粘贴后导入）");
        jsonArea.Height = 76;
        jsonArea.Bind(TextBox.TextProperty, new Binding(nameof(ForwarderViewModel.RulesJson)) { Source = _vm, Mode = BindingMode.TwoWay });
        rulesCard.Children.Add(jsonArea);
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

    /// <summary>切到本面板时调用：重新读取转发器状态与规则。</summary>
    public void Activate()
    {
        UpdateState();
        _ = _host.RunSafeAsync(_vm.RefreshAsync);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ForwarderViewModel.StateText))
        {
            UpdateState();
        }
        else if (e.PropertyName is nameof(ForwarderViewModel.AllSelected) && _allCheck.IsChecked != _vm.AllSelected)
        {
            _allCheck.IsChecked = _vm.AllSelected;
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

    private static Grid FieldRow(string label, out TextBox input, double width)
    {
        var palette = Ui.P;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
        var text = Ui.Text(label, 10.5, palette.Muted);
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        input = Ui.Input(mono: true, height: 26);
        input.Width = width;
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        return row;
    }

    private IReadOnlyList<UiColumn<AutomationRule>> BuildRuleColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<AutomationRule>("选", new GridLength(30), rule => Ui.Clickable(
                Ui.Text(_vm.IsChecked(rule.Id) ? "☑" : "☐", 12, _vm.IsChecked(rule.Id) ? palette.AccentText : palette.Muted),
                () => _vm.ToggleCheck(rule.Id),
                padding: new Thickness(2, 0, 2, 0))),
            new UiColumn<AutomationRule>("序号", new GridLength(42), rule => Ui.Text(rule.Order.ToString(), 10.5, palette.Muted, mono: true)),
            new UiColumn<AutomationRule>("名称", new GridLength(140), rule => Ui.Text(rule.Name, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<AutomationRule>("匹配条件", new GridLength(1, GridUnitType.Star), rule => Ui.Text(rule.Match, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<AutomationRule>("启用", new GridLength(52), rule => Ui.Text(rule.Enabled ? "启用" : "停用", 10, rule.Enabled ? palette.OkFg : palette.Muted)),
        ];
    }
}
