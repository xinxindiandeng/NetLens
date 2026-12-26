namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Services.Ai;

/// <summary>
/// AI Provider 设置面板（UI 规范 §26.4.19）：内置 Provider 列表、地址 / 模型编辑、API Key（只回是否已设）、
/// 当前生效切换（可关闭走离线回退）与测试连接；测试失败或未配置时如实显示降级原因（<c>AI-2001</c>）。
/// </summary>
internal sealed class AiProviderPanel
{
    private readonly MainWindow _host;
    private readonly AiProviderViewModel _vm;
    private readonly TextBlock _stateTag;

    /// <summary>构建 AI Provider 设置面板。</summary>
    /// <param name="host">宿主窗口（异常兜底）。</param>
    /// <param name="vm">视图模型。</param>
    public AiProviderPanel(MainWindow host, AiProviderViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        // 左侧：当前生效 + Provider 列表 + 状态
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8, Width = 340 };
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("sliders", 14, palette.Text));
        header.Children.Add(Ui.Text("AI Provider", 12, palette.Text, FontWeight.SemiBold));
        _stateTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(_stateTag);
        left.Children.Add(header);

        var activeCard = new StackPanel { Spacing = 6 };
        activeCard.Children.Add(Ui.Text("当前生效", 10, palette.Muted));
        var activeText = Ui.Text(string.Empty, 10.5, palette.Text, ellipsis: true);
        activeText.Bind(TextBlock.TextProperty, new Binding(nameof(AiProviderViewModel.ActiveText)) { Source = _vm });
        activeCard.Children.Add(activeText);
        var activeButtons = Ui.HStack(6);
        activeButtons.Children.Add(Ui.Clickable(
            Ui.Text("设为当前", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.SetActiveAsync()),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        activeButtons.Children.Add(Ui.Clickable(
            Ui.Text("关闭 AI（离线）", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.ClearActiveAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        activeCard.Children.Add(activeButtons);
        var activeCardControl = Ui.Card(activeCard, new Thickness(10));
        Grid.SetRow(activeCardControl, 1);
        left.Children.Add(activeCardControl);

        var listStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        listStack.Children.Add(Ui.Text("Provider 列表（点击选择）", 11, palette.Text, FontWeight.SemiBold));
        var list = Ui.TableList(
            BuildProviderColumns(),
            _vm.Providers,
            onSelect: row => _vm.Select(row.Id),
            "无 Provider",
            "内置 Provider 目录为空。",
            28);
        list.MaxHeight = 200;
        Grid.SetRow(list, 1);
        listStack.Children.Add(list);
        Grid.SetRow(listStack, 2);
        left.Children.Add(listStack);

        var status = new TextBlock
        {
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(AiProviderViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 3);
        left.Children.Add(status);

        // 右侧：配置表单 + 测试连接 + 说明
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8 };
        var form = new StackPanel { Spacing = 6 };
        form.Children.Add(Ui.Text("Provider 配置", 11, palette.Text, FontWeight.SemiBold));
        var selectedTitle = Ui.Text(string.Empty, 10.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        selectedTitle.Bind(TextBlock.TextProperty, new Binding(nameof(AiProviderViewModel.SelectedTitle)) { Source = _vm });
        form.Children.Add(selectedTitle);
        var selectedDesc = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        selectedDesc.Bind(TextBlock.TextProperty, new Binding(nameof(AiProviderViewModel.SelectedDescription)) { Source = _vm });
        form.Children.Add(selectedDesc);

        form.Children.Add(FieldRow("Base URL", out var baseUrlBox));
        baseUrlBox.Bind(TextBox.TextProperty, new Binding(nameof(AiProviderViewModel.BaseUrlText)) { Source = _vm, Mode = BindingMode.TwoWay });
        form.Children.Add(FieldRow("模型", out var modelBox));
        modelBox.Bind(TextBox.TextProperty, new Binding(nameof(AiProviderViewModel.ModelText)) { Source = _vm, Mode = BindingMode.TwoWay });
        form.Children.Add(FieldRow("API Key", out var keyBox));
        keyBox.Bind(TextBox.TextProperty, new Binding(nameof(AiProviderViewModel.ApiKeyText)) { Source = _vm, Mode = BindingMode.TwoWay });
        var keyHint = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        keyHint.Bind(TextBlock.TextProperty, new Binding(nameof(AiProviderViewModel.ApiKeyHint)) { Source = _vm });
        form.Children.Add(keyHint);

        var formButtons = Ui.HStack(6);
        formButtons.Children.Add(Ui.Clickable(
            Ui.Text("保存配置", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.SaveAsync()),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        formButtons.Children.Add(Ui.Clickable(
            Ui.Text("保存 Key（空白清除）", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.SaveApiKeyAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        form.Children.Add(formButtons);
        right.Children.Add(Ui.Card(form, new Thickness(10)));

        var testCard = new StackPanel { Spacing = 6 };
        testCard.Children.Add(Ui.Text("测试连接", 11, palette.Text, FontWeight.SemiBold));
        testCard.Children.Add(Ui.Text("向选中 Provider 发一条真实请求（先经 Prompt 脱敏）；失败或未配置时降级离线并记 AI-2001，不影响当前生效选择。", 10, palette.Muted));
        var promptBox = Ui.Input(watermark: "测试问题", height: 28);
        promptBox.Bind(TextBox.TextProperty, new Binding(nameof(AiProviderViewModel.TestPrompt)) { Source = _vm, Mode = BindingMode.TwoWay });
        testCard.Children.Add(promptBox);
        var testButtons = Ui.HStack(6);
        testButtons.Children.Add(Ui.Clickable(
            Ui.Text("测试连接", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.TestAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        testCard.Children.Add(testButtons);
        var output = Ui.TextArea(readOnly: true);
        output.Height = 110;
        output.Bind(TextBox.TextProperty, new Binding(nameof(AiProviderViewModel.TestOutput)) { Source = _vm });
        testCard.Children.Add(output);
        var testCardControl = Ui.Card(testCard, new Thickness(10));
        Grid.SetRow(testCardControl, 1);
        right.Children.Add(testCardControl);

        var notes = new StackPanel { Spacing = 4 };
        notes.Children.Add(Ui.Text("说明", 11, palette.Text, FontWeight.SemiBold));
        notes.Children.Add(Ui.Text("· 未选择 Provider 或调用失败时自动走离线回退（只说明未配置 AI，不伪装模型结论），并写 AI-2001 告警日志。", 10, palette.Muted));
        notes.Children.Add(Ui.Text("· API Key 只写凭据存储（当前为进程内存实现），不写入 config/ai-providers.json，界面只回是否已设置。", 10, palette.Muted));
        notes.Children.Add(Ui.Text("· Prompt 交给 Provider 前经 PromptRedactor 脱敏（鉴权头 / Cookie / Bearer / sk- / 邮箱 / 身份证 / 手机号 / 用户目录 / IPv4 / 卡号）。", 10, palette.Muted));
        notes.Children.Add(Ui.Text("· 当前仅支持 OpenAI Chat Completions 兼容端点（单轮问答）；流式、工具调用与包分析洞察管线仍为后续。", 10, palette.Muted));
        var notesCard = Ui.Card(notes, new Thickness(10));
        Grid.SetRow(notesCard, 2);
        right.Children.Add(notesCard);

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

    /// <summary>切到本面板时调用：重新读取设置与列表。</summary>
    public void Activate()
    {
        UpdateState();
        _ = _host.RunSafeAsync(() => _vm.RefreshAsync());
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AiProviderViewModel.StateText))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        var palette = Ui.P;
        _stateTag.Text = _vm.StateText;
        _stateTag.Foreground = _vm.StateText.StartsWith("已启用", StringComparison.Ordinal) ? palette.OkFg : palette.Muted;
    }

    private static Grid FieldRow(string label, out TextBox input)
    {
        var palette = Ui.P;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        var text = Ui.Text(label, 10.5, palette.Muted);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Width = 64;
        row.Children.Add(text);
        input = Ui.Input(mono: true);
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        return row;
    }

    private static IReadOnlyList<UiColumn<AiProviderSummary>> BuildProviderColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<AiProviderSummary>("标识", new GridLength(74), row => Ui.Text(row.Id, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<AiProviderSummary>("名称", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.DisplayName, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<AiProviderSummary>("Key", new GridLength(44), row => Ui.Text(row.HasApiKey ? "已设" : "未设", 10, row.HasApiKey ? palette.OkFg : palette.Muted)),
            new UiColumn<AiProviderSummary>("生效", new GridLength(44), row => Ui.Text(row.IsActive ? "当前" : "—", 10, row.IsActive ? palette.OkFg : palette.Muted)),
        ];
    }
}
