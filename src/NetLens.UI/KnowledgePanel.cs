namespace NetLens.UI;

using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;

/// <summary>知识面板纯文本格式化（无 UI 依赖，供面板与单测共用）。</summary>
internal static class KnowledgePanelText
{
    /// <summary>格式化一次知识回答（答案 / 来源 / 引用 / 特性 / 建议主题 / 缺口）。</summary>
    /// <param name="answer">知识回答 DTO。</param>
    public static string FormatAnswer(KnowledgeAnswerDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var builder = new StringBuilder();
        builder.AppendLine(answer.Answer);
        builder.AppendLine();
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"模式：{answer.Mode} · 来源：{SourceLabel(answer.Source, answer.UsedLlm)} · 置信度：{answer.Confidence:0.00}"));
        if (answer.Citations.Count > 0)
        {
            builder.AppendLine("引用：");
            for (var i = 0; i < answer.Citations.Count; i++)
            {
                var citation = answer.Citations[i];
                var section = string.IsNullOrEmpty(citation.SectionId) ? string.Empty : $" · 小节 {citation.SectionId}";
                builder.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{i + 1}] 《{citation.Title}》{section}（{citation.ArticleId}）：{citation.Snippet}"));
            }
        }
        else
        {
            builder.AppendLine("引用：（无已校验引用）");
        }

        if (answer.Traits.Count > 0)
        {
            builder.AppendLine("特性命中：");
            builder.AppendLine(FormatTraits(answer.Traits));
        }

        if (answer.SuggestedTopicIds.Count > 0)
        {
            builder.AppendLine("建议主题：" + string.Join(", ", answer.SuggestedTopicIds));
        }

        if (answer.Gaps.Count > 0)
        {
            builder.AppendLine("已记录知识缺口：" + string.Join(", ", answer.Gaps));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>格式化特性命中列表。</summary>
    /// <param name="traits">特性命中。</param>
    public static string FormatTraits(IReadOnlyList<TraitMatchDto> traits)
    {
        ArgumentNullException.ThrowIfNull(traits);
        if (traits.Count == 0)
        {
            return "未命中任何包特性。";
        }

        var builder = new StringBuilder();
        foreach (var trait in traits)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- {trait.Title} [{trait.Category} · {trait.Protocol} · {trait.Confidence:0.00}] {trait.Description}（证据：{trait.EvidenceKind}={trait.EvidenceValue}；{trait.EvidenceSummary}）"));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>格式化学习路径列表。</summary>
    /// <param name="paths">学习路径。</param>
    public static string FormatPaths(IReadOnlyList<LearningPathDto> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return "没有匹配的学习路径。";
        }

        var builder = new StringBuilder();
        foreach (var path in paths)
        {
            var protocol = string.IsNullOrEmpty(path.Protocol) ? "通用" : path.Protocol;
            builder.AppendLine($"{path.Title}（{path.Id} · {protocol} · {path.Level}）：{path.Description}");
            foreach (var step in path.Steps)
            {
                var prerequisites = step.PrerequisiteTopicIds.Count == 0
                    ? string.Empty
                    : $"；前置：{string.Join(", ", step.PrerequisiteTopicIds)}";
                builder.AppendLine($"  {step.TopicId} {step.Title} → {step.Goal}{prerequisites}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>格式化最近知识缺口。</summary>
    /// <param name="gaps">缺口摘要。</param>
    public static string FormatGaps(IReadOnlyList<KnowledgeGapSummary> gaps)
    {
        ArgumentNullException.ThrowIfNull(gaps);
        if (gaps.Count == 0)
        {
            return "暂无知识缺口记录。";
        }

        var builder = new StringBuilder();
        foreach (var gap in gaps)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- {gap.NormalizedQuestion}（{gap.Count} 次，最近 {gap.LastAt:yyyy-MM-dd HH:mm}）"));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>来源标签（离线 / LLM 润色 / LLM 回退）。</summary>
    /// <param name="source">来源标识。</param>
    /// <param name="usedLlm">是否实际使用 LLM。</param>
    public static string SourceLabel(string? source, bool usedLlm) => source switch
    {
        "llm-polished" => "LLM 润色",
        "llm-fallback" => "LLM 回退离线",
        _ => usedLlm ? "离线（LLM 未生效）" : "离线知识库",
    };
}

/// <summary>
/// 知识助手面板（M18 / UI 规范 §26.4 知识面板）：特性 / 搜索 / 问一问 / 字段帮助 / 学习路径 / 缺口，
/// 全部经 <see cref="QueryPacketKnowledgeUseCase"/>（离线优先，允许 LLM 时由服务尝试润色并回退）；
/// 回答带引用与来源标注，无引用时不编造。
/// </summary>
internal sealed class KnowledgePanel
{
    private readonly QueryPacketKnowledgeUseCase _useCase;
    private readonly Func<long?> _currentPacketId;
    private readonly TextBox _question;
    private readonly TextBox _protocol;
    private readonly TextBox _field;
    private readonly TextBox _fieldValue;
    private readonly CheckBox _allowLlm;
    private readonly TextBlock _status;
    private readonly TextBox _output;

    /// <summary>构建知识助手面板。</summary>
    /// <param name="useCase">包知识查询用例（组合根必装配）。</param>
    /// <param name="currentPacketId">当前选中封包 Id（无选中返回 <c>null</c>）。</param>
    public KnowledgePanel(QueryPacketKnowledgeUseCase useCase, Func<long?> currentPacketId)
    {
        ArgumentNullException.ThrowIfNull(useCase);
        ArgumentNullException.ThrowIfNull(currentPacketId);
        _useCase = useCase;
        _currentPacketId = currentPacketId;
        var palette = Ui.P;

        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("cube", 14, palette.Text));
        header.Children.Add(Ui.Text("知识助手", 12, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text(
            "离线知识库 + 包特性匹配（引用校验；LLM 未接入时自动回退离线）",
            10,
            palette.Muted,
            ellipsis: true));

        _question = Ui.Input(watermark: "问题或关键词，如 HTTP 状态码 502 是什么原因");
        _protocol = Ui.Input(watermark: "协议（可空：http / dns / tls / tcp / udp …，或 all）", mono: true);
        _field = Ui.Input(watermark: "字段名（字段帮助模式必填，如 Content-Length）", mono: true);
        _fieldValue = Ui.Input(watermark: "字段值（可选）", mono: true);
        _allowLlm = new CheckBox { Content = "允许 LLM 润色（未接入 / 失败自动回退离线）", FontSize = 10.5, Foreground = palette.Muted };

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(PanelButton("特性（当前包）", () => RunTraitsAsync(), accent: true));
        actions.Children.Add(PanelButton("搜索", () => RunAskAsync("search")));
        actions.Children.Add(PanelButton("问一问", () => RunAskAsync("ask")));
        actions.Children.Add(PanelButton("字段帮助", RunFieldHelpAsync));
        actions.Children.Add(PanelButton("学习路径", RunPathsAsync));
        actions.Children.Add(PanelButton("知识缺口", () => RunGapsAsync()));

        _status = Ui.Text("选一条封包查看特性，或输入问题后点「搜索 / 问一问」。", 10.5, palette.Muted, ellipsis: true);
        _status.TextWrapping = TextWrapping.Wrap;
        _output = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = Ui.MonoFont,
            FontSize = 11,
            MinHeight = 240,
            Text = string.Empty,
        };

        var form = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Labeled("问题 / 关键词", _question),
                Labeled("协议过滤", _protocol),
                Labeled("字段名", _field),
                Labeled("字段值", _fieldValue),
                _allowLlm,
                actions,
                _status,
                _output,
            },
        };

        Root = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 10,
                Margin = new Thickness(12, 10, 12, 10),
                Children = { header, form },
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>执行一次特性匹配（使用当前选中封包）。</summary>
    internal async Task RunTraitsAsync()
    {
        var packetId = _currentPacketId();
        if (packetId is null)
        {
            _status.Text = "⚠ 请先在「详情 / 封包」面板选中一条封包，再查看特性。";
            return;
        }

        try
        {
            var result = await _useCase.GetTraitsAsync(new GetPacketTraitsQuery(packetId.Value), CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                _status.Text = "⚠ 特性匹配失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            _output.Text = KnowledgePanelText.FormatTraits(result.Value);
            _status.Text = $"包 #{packetId.Value} 命中 {result.Value.Count} 条特性（离线确定性规则）。";
        }
        catch (Exception ex)
        {
            _status.Text = "⚠ 特性匹配失败：" + ex.Message;
        }
    }

    /// <summary>执行搜索 / 问一问（由 <paramref name="mode"/> 区分）。</summary>
    /// <param name="mode">模式名（search / ask）。</param>
    internal async Task RunAskAsync(string mode)
    {
        var question = (_question.Text ?? string.Empty).Trim();
        if (question.Length == 0)
        {
            _status.Text = "⚠ 请先填写问题或关键词。";
            return;
        }

        try
        {
            var packetId = string.Equals(mode, "ask", StringComparison.OrdinalIgnoreCase) ? _currentPacketId() : null;
            var dto = new PacketKnowledgeQueryDto(
                mode,
                question,
                PacketId: packetId,
                Protocol: NullIfBlank(_protocol.Text),
                AllowLlm: _allowLlm.IsChecked == true);
            var result = await _useCase.AskAsync(new AskPacketKnowledgeQuery(dto), CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                _status.Text = "⚠ 知识查询失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            _output.Text = KnowledgePanelText.FormatAnswer(result.Value);
            _status.Text = $"查询完成（来源：{KnowledgePanelText.SourceLabel(result.Value.Source, result.Value.UsedLlm)}，引用 {result.Value.Citations.Count} 条）。";
        }
        catch (Exception ex)
        {
            _status.Text = "⚠ 知识查询失败：" + ex.Message;
        }
    }

    /// <summary>执行字段帮助查询。</summary>
    internal async Task RunFieldHelpAsync()
    {
        var field = (_field.Text ?? string.Empty).Trim();
        if (field.Length == 0)
        {
            _status.Text = "⚠ 字段帮助需要填写字段名（如 Content-Length）。";
            return;
        }

        try
        {
            var result = await _useCase.GetFieldHelpAsync(
                new GetFieldHelpQuery(_protocol.Text ?? string.Empty, field, NullIfBlank(_fieldValue.Text)),
                CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                _status.Text = "⚠ 字段帮助查询失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            _output.Text = KnowledgePanelText.FormatAnswer(result.Value);
            _status.Text = $"字段 {field} 帮助完成（引用 {result.Value.Citations.Count} 条）。";
        }
        catch (Exception ex)
        {
            _status.Text = "⚠ 字段帮助查询失败：" + ex.Message;
        }
    }

    /// <summary>列出学习路径（按协议过滤，空 = 全部）。</summary>
    internal async Task RunPathsAsync()
    {
        try
        {
            var result = await _useCase.ListLearningPathsAsync(NullIfBlank(_protocol.Text), CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                _status.Text = "⚠ 读取学习路径失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            _output.Text = KnowledgePanelText.FormatPaths(result.Value);
            _status.Text = $"共 {result.Value.Count} 条学习路径。";
        }
        catch (Exception ex)
        {
            _status.Text = "⚠ 读取学习路径失败：" + ex.Message;
        }
    }

    /// <summary>显示最近知识缺口。</summary>
    internal Task RunGapsAsync()
    {
        var gaps = _useCase.GetGaps(10);
        _output.Text = KnowledgePanelText.FormatGaps(gaps);
        _status.Text = $"最近知识缺口 {gaps.Count} 条（问题归一化计数，上限 200）。";
        return Task.CompletedTask;
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static StackPanel Labeled(string label, Control control) => new()
    {
        Spacing = 3,
        Children =
        {
            Ui.Text(label, 10.5, Ui.P.Muted),
            control,
        },
    };

    private static Border PanelButton(string label, Func<Task> action, bool accent = false)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(label, 10.5, accent ? palette.AccentFg : palette.Muted, accent ? FontWeight.SemiBold : FontWeight.Normal),
            () => _ = action(),
            bg: accent ? palette.Accent : null,
            hover: accent ? palette.Accent : null,
            border: accent ? null : palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
    }
}
