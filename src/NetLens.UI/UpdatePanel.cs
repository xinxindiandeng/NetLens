namespace NetLens.UI;

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// 更新面板（UI 规范 §26.4.18）：当前版本 / 渠道切换 / 检查更新 / 生成计划（干跑）/ 回滚最近 / 热插拔组件列表。
/// 版本源未接入、无回滚点、无组件宿主等情况一律如实显示中文原因，不伪造成功。
/// </summary>
internal sealed class UpdatePanel
{
    private static readonly string[] Channels = ["Stable", "Beta", "Nightly"];

    private readonly MainWindow _host;
    private readonly UpdateViewModel _vm;
    private readonly TextBlock _versionTag;
    private readonly TextBlock _channelTag;
    private bool _loaded;

    /// <summary>构建更新面板。</summary>
    /// <param name="host">宿主窗口（异常兜底）。</param>
    /// <param name="vm">更新视图模型。</param>
    public UpdatePanel(MainWindow host, UpdateViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        _host = host;
        _vm = vm;
        var palette = Ui.P;

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };

        // 头部：版本 / 渠道 / 操作按钮
        var headerStack = new StackPanel { Spacing = 8 };
        var titleRow = Ui.WrapStack(8);
        titleRow.Children.Add(Ui.Icon("share", 14, palette.Text));
        titleRow.Children.Add(Ui.Text("更新与热插拔", 12, palette.Text, FontWeight.SemiBold));
        _versionTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = palette.OkFg, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_versionTag);
        _channelTag = new TextBlock { FontSize = 10, Foreground = palette.Muted, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_channelTag);
        headerStack.Children.Add(titleRow);

        var actionRow = Ui.WrapStack(6);
        actionRow.Children.Add(ActionButton("刷新", () => _ = _host.RunSafeAsync(() => _vm.LoadAsync()), primary: true));
        actionRow.Children.Add(ActionButton("检查更新", () => _ = _host.RunSafeAsync(() => _vm.CheckAsync())));
        actionRow.Children.Add(ActionButton("生成计划", () => _ = _host.RunSafeAsync(() => _vm.PlanAsync())));
        actionRow.Children.Add(ActionButton("回滚最近", () => _ = _host.RunSafeAsync(() => _vm.RollbackAsync())));
        actionRow.Children.Add(ActionButton("刷新热插拔", () => _ = _host.RunSafeAsync(() => _vm.RefreshHotSwapAsync())));
        headerStack.Children.Add(actionRow);

        var channelRow = Ui.WrapStack(6);
        channelRow.Children.Add(Ui.Text("发布渠道", 10.5, palette.Muted));
        foreach (var channel in Channels)
        {
            var name = channel;
            channelRow.Children.Add(Ui.Clickable(
                Ui.Text(name, 10.5, palette.AccentText),
                () => _ = _host.RunSafeAsync(() => _vm.SetChannelAsync(name)),
                bg: palette.Surface,
                border: palette.Border,
                radius: 999,
                padding: new Thickness(10, 3, 10, 3)));
        }

        // 换行容器里不能靠 ellipsis 兜底（测量宽度不受限），用 MaxWidth 约束后再省略
        var channelHint = Ui.Text("切换渠道后需重新检查更新；版本源未接入时检查结果会如实显示不可用。", 10, palette.Muted, ellipsis: true);
        channelHint.MaxWidth = 360;
        channelRow.Children.Add(channelHint);
        headerStack.Children.Add(channelRow);
        root.Children.Add(Ui.Card(headerStack, new Thickness(10)));

        // 状态摘要
        var summaryStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        summaryStack.Children.Add(Ui.Text("状态与检查结果", 11, palette.Text, FontWeight.SemiBold));
        var summary = Ui.TextArea(readOnly: true);
        summary.Height = 66;
        summary.Bind(TextBox.TextProperty, new Binding(nameof(UpdateViewModel.Summary)) { Source = _vm });
        Grid.SetRow(summary, 1);
        summaryStack.Children.Add(summary);
        Grid.SetRow(summaryStack, 1);
        root.Children.Add(summaryStack);

        // 计划摘要
        var planStack = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 4 };
        planStack.Children.Add(Ui.Text("更新计划（干跑，不下载、不应用）", 11, palette.Text, FontWeight.SemiBold));
        var plan = Ui.TextArea(readOnly: true);
        plan.Height = 88;
        plan.Bind(TextBox.TextProperty, new Binding(nameof(UpdateViewModel.PlanText)) { Source = _vm });
        Grid.SetRow(plan, 1);
        planStack.Children.Add(plan);
        Grid.SetRow(planStack, 2);
        root.Children.Add(planStack);

        // 热插拔
        var hotSwapStack = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 4 };
        var hotSwapHeader = Ui.HStack(8);
        hotSwapHeader.Children.Add(Ui.Text("热插拔管理", 11, palette.Text, FontWeight.SemiBold));
        var hotSwapText = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        hotSwapText.Bind(TextBlock.TextProperty, new Binding(nameof(UpdateViewModel.HotSwapText)) { Source = _vm });
        hotSwapHeader.Children.Add(hotSwapText);
        hotSwapStack.Children.Add(hotSwapHeader);
        var status = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        status.Bind(TextBlock.TextProperty, new Binding(nameof(UpdateViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 1);
        hotSwapStack.Children.Add(status);
        var components = Ui.TableList(
            BuildComponentColumns(),
            _vm.Components,
            onSelect: null,
            "暂无可热插拔组件",
            "当前模块骨架未登记组件宿主；热插拔切换实现待模块侧补齐。",
            28);
        Grid.SetRow(components, 2);
        hotSwapStack.Children.Add(components);
        Grid.SetRow(hotSwapStack, 3);
        root.Children.Add(hotSwapStack);

        Root = root;
        _vm.PropertyChanged += OnVmChanged;
        UpdateState();
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>切到本面板时调用：首次自动读取版本 / 渠道 / 状态与热插拔列表。</summary>
    public void Activate()
    {
        UpdateState();
        if (!_loaded)
        {
            _loaded = true;
            _ = _host.RunSafeAsync(() => _vm.LoadAsync());
        }
    }

    private static Border ActionButton(string text, Action onClick, bool primary = false)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(text, 10.5, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : null),
            onClick,
            bg: primary ? palette.Accent : palette.Surface,
            hover: primary ? palette.Accent : null,
            border: primary ? null : palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UpdateViewModel.CurrentVersionText) or nameof(UpdateViewModel.ChannelText))
        {
            UpdateState();
        }
    }

    private void UpdateState()
    {
        _versionTag.Text = $"v{_vm.CurrentVersionText}";
        _channelTag.Text = $"渠道：{_vm.ChannelText}";
    }

    private static IReadOnlyList<UiColumn<UpdateComponentRow>> BuildComponentColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<UpdateComponentRow>("组件", new GridLength(150), row => Ui.Text(row.ComponentId, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<UpdateComponentRow>("名称", new GridLength(140), row => Ui.Text(row.DisplayName, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<UpdateComponentRow>("版本", new GridLength(80), row => Ui.Text(row.Version, 10, palette.Muted, mono: true)),
            new UiColumn<UpdateComponentRow>("运行态", new GridLength(80), row => Ui.Text(row.State, 10, palette.Muted)),
            new UiColumn<UpdateComponentRow>("热插拔", new GridLength(110), row => Ui.Text(row.HotSwap, 10, palette.Muted)),
            new UiColumn<UpdateComponentRow>("说明", new GridLength(1, GridUnitType.Star), row => Ui.Text(row.Note, 10, palette.Muted, ellipsis: true)),
        ];
    }
}
