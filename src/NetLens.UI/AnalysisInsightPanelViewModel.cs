namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// AI 分析面板视图模型（F109 / F86，UI 规范 §26.4 分析组）：订阅 <see cref="AnalysisInsightStreamed"/> 收流式洞察，
/// 「开始分析」调 <see cref="AnalyzeTrafficUseCase.AnalyzeStreamingAsync"/>（会话范围），
/// 「AI 解释当前包」「生成过滤建议」调 <see cref="AiAssistUseCase"/>；失败原因中文写状态行。
/// 洞察入库只走事件订阅一条路径（用例内部逐条发布），避免与流式返回值重复入列。
/// </summary>
public sealed class AnalysisInsightPanelViewModel : ObservableObject, IDisposable
{
    private const int DefaultMaxInsights = 12;
    private const int MaxKeptInsights = 200;

    private readonly AnalyzeTrafficUseCase? _analyze;
    private readonly AiAssistUseCase? _ai;
    private readonly IDisposable? _subscription;

    private string _statusText;
    private string _explanationText = "尚未解释任何封包：先在上方封包列表选中一条，再点「AI 解释当前包」。";
    private string _filterRequest = string.Empty;
    private string _suggestionText = "尚未生成过滤建议。";
    private bool _offlineOnly = true;
    private bool _running;

    /// <summary>构造视图模型。</summary>
    /// <param name="analyze">包分析用例（可空表示宿主未装配）。</param>
    /// <param name="ai">AI 辅助用例（可空表示宿主未装配）。</param>
    /// <param name="events">应用事件总线（可空表示不接收别处发起的分析洞察）。</param>
    public AnalysisInsightPanelViewModel(AnalyzeTrafficUseCase? analyze, AiAssistUseCase? ai, IAppEventBus? events = null)
    {
        _analyze = analyze;
        _ai = ai;
        _statusText = analyze is null
            ? "未装配：宿主未注册 AnalyzeTrafficUseCase。"
            : "尚未分析：选择一条会话后点「开始分析」。";
        _subscription = events?.Subscribe<AnalysisInsightStreamed>((evt, _) =>
        {
            if (evt.Insight is not null)
            {
                AddInsight(evt.Insight);
            }

            return ValueTask.CompletedTask;
        });
    }

    /// <summary>收到的洞察（最新在前，上限 200 条）。</summary>
    public ObservableCollection<AnalysisInsight> Insights { get; } = [];

    /// <summary>状态行文本（失败原因以中文给出）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>包解释正文（离线摘要或模型回答）。</summary>
    public string ExplanationText
    {
        get => _explanationText;
        private set => SetProperty(ref _explanationText, value);
    }

    /// <summary>自然语言筛选需求输入。</summary>
    public string FilterRequest
    {
        get => _filterRequest;
        set => SetProperty(ref _filterRequest, value ?? string.Empty);
    }

    /// <summary>过滤建议输出（表达式 + 来源说明）。</summary>
    public string SuggestionText
    {
        get => _suggestionText;
        private set => SetProperty(ref _suggestionText, value);
    }

    /// <summary>只走离线摘要 / 离线启发式（不请求模型）。</summary>
    public bool OfflineOnly
    {
        get => _offlineOnly;
        set => SetProperty(ref _offlineOnly, value);
    }

    /// <summary>是否正在分析（按钮可用性）。</summary>
    public bool CanRun => !_running;

    /// <summary>按当前会话做一次流式分析（洞察经事件总线入列）。</summary>
    /// <param name="sessionId">会话 Id（无会话时给提示，不发请求）。</param>
    public async Task RunAnalysisAsync(long? sessionId)
    {
        if (_analyze is null)
        {
            StatusText = "未装配：宿主未注册 AnalyzeTrafficUseCase。";
            return;
        }

        if (sessionId is not > 0)
        {
            StatusText = "请先在会话列表选择一条会话（本轮分析范围为当前会话）。";
            return;
        }

        _running = true;
        OnPropertyChanged(nameof(CanRun));
        StatusText = "正在分析…";
        var before = Insights.Count;
        try
        {
            var command = new AnalyzeTrafficCommand(
                AnalysisKind.General,
                new AnalysisScope(AnalysisScopeKind.Session, SessionId: sessionId),
                OfflineOnly: OfflineOnly,
                MaxInsights: DefaultMaxInsights);
            string? warning = null;
            string? error = null;
            await foreach (var evt in _analyze.AnalyzeStreamingAsync(command).ConfigureAwait(true))
            {
                switch (evt.Kind)
                {
                    case AnalysisStreamEventKind.Progress when evt.Progress is { } progress:
                        StatusText = $"正在分析… {progress.Stage}（{progress.Percent}%）";
                        break;
                    case AnalysisStreamEventKind.Warning:
                        warning = evt.Warning;
                        break;
                    case AnalysisStreamEventKind.Error:
                        error = evt.ErrorCode ?? "未知错误";
                        break;
                    default:
                        break;
                }
            }

            var added = Insights.Count - before;
            StatusText = error is not null
                ? $"分析失败：{error}（已收 {added} 条洞察）。"
                : warning is not null
                    ? $"分析完成：新增 {added} 条洞察（警告：{warning}）。"
                    : $"分析完成：新增 {added} 条洞察。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：未预期异常：{ex.Message}";
        }
        finally
        {
            _running = false;
            OnPropertyChanged(nameof(CanRun));
        }
    }

    /// <summary>用 AI（或离线摘要）解释当前选中的包。</summary>
    /// <param name="packetId">选中包 Id（无选中时给提示）。</param>
    public async Task ExplainPacketAsync(long? packetId)
    {
        if (_ai is null)
        {
            StatusText = "未装配：宿主未注册 AiAssistUseCase。";
            return;
        }

        if (packetId is not > 0)
        {
            StatusText = "请先在封包列表选中一条封包，再点「AI 解释当前包」。";
            return;
        }

        try
        {
            StatusText = $"正在解释包 #{packetId}…";
            var result = await _ai
                .ExplainPacketAsync(new AiExplainPacketCommand(packetId.Value, OfflineOnly))
                .ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                ExplanationText = "解释失败：" + (result.Error?.Message ?? "未知原因");
                StatusText = "包解释失败。";
                return;
            }

            var explanation = result.Value;
            var experts = explanation.Experts.Count == 0
                ? string.Empty
                : $"\n\n专家提示：{string.Join("；", explanation.Experts.Select(static expert => expert.Summary))}";
            var degrade = explanation.Answer.ErrorCode is null ? string.Empty : $"（降级码 {explanation.Answer.ErrorCode}）";
            ExplanationText = explanation.Summary + experts + degrade;
            StatusText = explanation.Answer.FromAi
                ? $"包 #{packetId} 解释完成（模型回答）。"
                : $"包 #{packetId} 解释完成（离线确定性摘要）。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：未预期异常：{ex.Message}";
        }
    }

    /// <summary>把自然语言筛选需求转成显示过滤器建议（确定性映射始终可用）。</summary>
    public async Task SuggestFilterAsync()
    {
        if (_ai is null)
        {
            StatusText = "未装配：宿主未注册 AiAssistUseCase。";
            return;
        }

        var request = FilterRequest.Trim();
        if (request.Length == 0)
        {
            StatusText = "请先填写筛选需求，例如「只看 5xx 的 HTTP 响应」。";
            return;
        }

        try
        {
            var result = await _ai.SuggestFilterAsync(request).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                SuggestionText = "生成失败：" + (result.Error?.Message ?? "未知原因");
                StatusText = "过滤建议生成失败。";
                return;
            }

            var suggestion = result.Value;
            var rationale = string.IsNullOrWhiteSpace(suggestion.Rationale) ? string.Empty : $"\n依据：{suggestion.Rationale}";
            var degrade = suggestion.ErrorCode is null ? string.Empty : $"（降级码 {suggestion.ErrorCode}）";
            SuggestionText = $"{suggestion.Filter}\n来源：{(suggestion.FromAi ? "模型" : "确定性映射")}{degrade}{rationale}";
            StatusText = $"已生成过滤建议：{suggestion.Filter}";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：未预期异常：{ex.Message}";
        }
    }

    /// <summary>清空已收洞察。</summary>
    public void Clear()
    {
        Insights.Clear();
        StatusText = "已清空洞察列表。";
    }

    /// <summary>退订应用事件总线。</summary>
    public void Dispose() => _subscription?.Dispose();

    private void AddInsight(AnalysisInsight insight)
    {
        Insights.Insert(0, insight);
        while (Insights.Count > MaxKeptInsights)
        {
            Insights.RemoveAt(Insights.Count - 1);
        }
    }
}
