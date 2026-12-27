namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// AI 分析面板（F109 / F86，UI 规范 §26.4 分析组）：「开始分析」按当前会话流式产出洞察表，
/// 「AI 解释当前包」与「生成过滤建议」两个按钮经 <c>AiAssistUseCase</c>，失败原因中文写状态行。
/// </summary>
internal sealed class AnalysisInsightPanel
{
    private readonly MainWindow _host;
    private readonly AnalysisInsightPanelViewModel _vm;
    private readonly Func<long?> _currentPacketId;
    private readonly Func<long?> _currentSessionId;

    /// <summary>构建面板。</summary>
    /// <param name="host">宿主窗口（异常兜底）。</param>
    /// <param name="vm">视图模型。</param>
    /// <param name="currentPacketId">当前选中封包 Id（无选中返回 <c>null</c>）。</param>
    /// <param name="currentSessionId">当前会话 Id（无会话返回 <c>null</c>）。</param>
    public AnalysisInsightPanel(
        MainWindow host,
        AnalysisInsightPanelViewModel vm,
        Func<long?> currentPacketId,
        Func<long?> currentSessionId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(currentPacketId);
        ArgumentNullException.ThrowIfNull(currentSessionId);
        _host = host;
        _vm = vm;
        _currentPacketId = currentPacketId;
        _currentSessionId = currentSessionId;
        var palette = Ui.P;

        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("diag", 14, palette.Text));
        header.Children.Add(Ui.Text("AI 分析", 12, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text(
            "流式洞察（离线启发式优先）+ 包解释 + 过滤建议",
            10,
            palette.Muted,
            ellipsis: true));

        // 左栏：分析 / 包解释 / 过滤建议
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"), RowSpacing = 8, Width = 380 };

        var analyzeCard = new StackPanel { Spacing = 6 };
        analyzeCard.Children.Add(Ui.Text("流式分析（当前会话）", 10.5, palette.Text, FontWeight.SemiBold));
        var offlineBox = new CheckBox
        {
            Content = "离线优先：只走启发式，不请求模型",
            FontSize = 10.5,
            Foreground = palette.Muted,
            IsChecked = _vm.OfflineOnly,
        };
        offlineBox.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(AnalysisInsightPanelViewModel.OfflineOnly)) { Source = _vm, Mode = BindingMode.TwoWay });
        analyzeCard.Children.Add(offlineBox);
        var analyzeButtons = Ui.HStack(6);
        var runButton = Ui.Clickable(
            Ui.Text("开始分析", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.RunAnalysisAsync(_currentSessionId())),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));
        runButton.Bind(InputElement.IsEnabledProperty, new Binding(nameof(AnalysisInsightPanelViewModel.CanRun)) { Source = _vm });
        analyzeButtons.Children.Add(runButton);
        analyzeButtons.Children.Add(SmallButton("清空", () =>
        {
            _vm.Clear();
            return Task.CompletedTask;
        }));
        analyzeCard.Children.Add(analyzeButtons);
        var analyzeCardControl = Ui.Card(analyzeCard, new Thickness(10));
        left.Children.Add(analyzeCardControl);

        var explainCard = new StackPanel { Spacing = 6 };
        explainCard.Children.Add(Ui.Text("AI 解释当前包", 10.5, palette.Text, FontWeight.SemiBold));
        explainCard.Children.Add(SmallButton("AI 解释当前包", () => _vm.ExplainPacketAsync(_currentPacketId())));
        var explanationBox = Ui.TextArea(readOnly: true);
        explanationBox.Height = 120;
        explanationBox.Bind(TextBox.TextProperty, new Binding(nameof(AnalysisInsightPanelViewModel.ExplanationText)) { Source = _vm });
        explainCard.Children.Add(explanationBox);
        var explainCardControl = Ui.Card(explainCard, new Thickness(10));
        Grid.SetRow(explainCardControl, 1);
        left.Children.Add(explainCardControl);

        var filterCard = new StackPanel { Spacing = 6 };
        filterCard.Children.Add(Ui.Text("过滤建议（自然语言 → 显示过滤器）", 10.5, palette.Text, FontWeight.SemiBold));
        var filterInput = Ui.Input(watermark: "如：只看 5xx 的 HTTP 响应", height: 26);
        filterInput.Bind(TextBox.TextProperty, new Binding(nameof(AnalysisInsightPanelViewModel.FilterRequest)) { Source = _vm, Mode = BindingMode.TwoWay });
        filterCard.Children.Add(filterInput);
        filterCard.Children.Add(SmallButton("生成过滤建议", _vm.SuggestFilterAsync));
        var suggestionBox = Ui.TextArea(readOnly: true);
        suggestionBox.Height = 96;
        suggestionBox.Bind(TextBox.TextProperty, new Binding(nameof(AnalysisInsightPanelViewModel.SuggestionText)) { Source = _vm });
        filterCard.Children.Add(suggestionBox);
        var filterCardControl = Ui.Card(filterCard, new Thickness(10));
        Grid.SetRow(filterCardControl, 2);
        left.Children.Add(filterCardControl);

        var status = new TextBlock
        {
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(AnalysisInsightPanelViewModel.StatusText)) { Source = _vm });
        Grid.SetRow(status, 4);
        left.Children.Add(status);

        // 右栏：洞察表 + 明细
        var detail = Ui.TextArea(readOnly: true);
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 8 };
        var table = Ui.TableList(
            BuildColumns(),
            _vm.Insights,
            insight =>
            {
                var builder = new System.Text.StringBuilder();
                builder.AppendLine($"{insight.Title}（{insight.Kind} · {SeverityLabel(insight.Severity)} · 置信度 {insight.Confidence:0.00}）");
                builder.AppendLine(insight.Summary);
                if (!string.IsNullOrWhiteSpace(insight.RootCause))
                {
                    builder.AppendLine("根因假设：" + insight.RootCause);
                }

                if (!string.IsNullOrWhiteSpace(insight.SuggestedFix))
                {
                    builder.AppendLine("建议：" + insight.SuggestedFix);
                }

                builder.AppendLine($"引擎：{insight.Engine}（{insight.ModelId ?? "无模型"}）· 证据 {insight.Evidence.Count} 条");
                detail.Text = builder.ToString().TrimEnd();
            },
            "暂无洞察",
            "选择会话后点「开始分析」（离线启发式即可产出）。",
            28);
        right.Children.Add(Ui.Card(table, new Thickness(8)));

        detail.Height = 150;
        var detailCard = Ui.Card(detail, new Thickness(8));
        Grid.SetRow(detailCard, 2);
        right.Children.Add(detailCard);

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(new StackPanel { Spacing = 10, Children = { header, left } });
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        Root = root;
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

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

    private static string SeverityLabel(InsightSeverity severity) => severity switch
    {
        InsightSeverity.High => "高",
        InsightSeverity.Medium => "中",
        InsightSeverity.Low => "低",
        InsightSeverity.Info => "信息",
        _ => "严重",
    };

    private static IReadOnlyList<UiColumn<AnalysisInsight>> BuildColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<AnalysisInsight>("严重度", new GridLength(60), insight => Ui.Text(
                SeverityLabel(insight.Severity),
                10.5,
                insight.Severity switch
                {
                    InsightSeverity.High or InsightSeverity.Critical => palette.BadFg,
                    InsightSeverity.Medium => palette.TagAmberFg,
                    _ => palette.Muted,
                })),
            new UiColumn<AnalysisInsight>("标题", new GridLength(1, GridUnitType.Star), insight => Ui.Text(insight.Title, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<AnalysisInsight>("类型", new GridLength(92), insight => Ui.Text(insight.Kind.ToString(), 10, palette.Muted, mono: true)),
            new UiColumn<AnalysisInsight>("置信度", new GridLength(64), insight => Ui.Text(insight.Confidence.ToString("0.00"), 10, palette.Muted, mono: true)),
        ];
    }
}
