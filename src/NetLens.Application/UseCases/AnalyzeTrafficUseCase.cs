namespace NetLens.Application.UseCases;

using System.Runtime.CompilerServices;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Analysis;
using NetLens.Services.Filtering;

/// <summary>流式分析命令（§12.6）：范围 / 剧本 / 离线开关 / 条数上限。</summary>
/// <param name="Kind">分析目标类型。</param>
/// <param name="Scope">分析范围。</param>
/// <param name="PlaybookId">指定剧本 Id（可空，由引擎按类型回落）。</param>
/// <param name="OfflineOnly">只走离线启发式，不调用 LLM。</param>
/// <param name="MaxInsights">最大洞察条数（1~200）。</param>
/// <param name="TimeBudget">本次分析时间预算（可空，用服务默认）。</param>
public sealed record AnalyzeTrafficCommand(
    AnalysisKind Kind,
    AnalysisScope Scope,
    string? PlaybookId = null,
    bool OfflineOnly = false,
    int MaxInsights = 12,
    TimeSpan? TimeBudget = null);

/// <summary>字段解释命令（F111 / §12.6）：包 Id + 字段过滤名。</summary>
/// <param name="PacketId">包 Id。</param>
/// <param name="FilterName">字段过滤名（如 <c>tcp.analysis.flags</c>）。</param>
public sealed record ExplainFieldCommand(long PacketId, string FilterName);

/// <summary>洞察反馈命令（F113 / §12.6）：采纳 / 拒绝 / 忽略，只更新排序先验，不训练模型。</summary>
/// <param name="InsightId">洞察 Id。</param>
/// <param name="Feedback">反馈类型。</param>
/// <param name="SessionId">会话 Id（可空）。</param>
public sealed record SubmitInsightFeedbackCommand(string InsightId, AnalysisFeedback Feedback, long? SessionId = null);

/// <summary>
/// 用例：包分析（§12.6 <c>AnalyzeTrafficUseCase</c>）。已落地流式入口（F109）、范围校验（F97）、字段解释（F111）
/// 与洞察反馈（F113）：流式 = 校验参数 → 交 <see cref="PacketAnalysisService.AnalyzeStreamingAsync"/> → 每条洞察投影
/// DTO 并经 <see cref="IAppEventBus"/> 发布 <see cref="AnalysisInsightStreamed"/>；字段解释 = 交
/// <see cref="PacketAnalysisService.ExplainFieldAsync"/> → <see cref="AnalysisInsightDto"/>；反馈 = 交
/// <see cref="PacketAnalysisService.RecordFeedbackAsync"/>。一次性 <c>AnalyzeAsync</c> 与应用洞察命令尚未接入。
/// </summary>
public sealed class AnalyzeTrafficUseCase
{
    private readonly PacketAnalysisService _analysis;
    private readonly FilterSearchService _filters;
    private readonly UseCaseRunner _runner;
    private readonly IAppEventBus? _bus;

    /// <summary>构造用例。</summary>
    /// <param name="analysis">包分析服务门面。</param>
    /// <param name="filters">过滤服务（仅用于校验 <c>FilterResult</c> 范围的表达式可编译）。</param>
    /// <param name="runner">用例执行器（结果日志与异常分类）。</param>
    /// <param name="bus">应用事件总线（可空；有则逐条发布洞察事件）。</param>
    public AnalyzeTrafficUseCase(PacketAnalysisService analysis, FilterSearchService filters, UseCaseRunner runner, IAppEventBus? bus = null)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(runner);
        _analysis = analysis;
        _filters = filters;
        _runner = runner;
        _bus = bus;
    }

    /// <summary>流式分析：范围缺失 / 条数越界抛 <c>Validation</c>，无引擎由服务抛 <c>Unsupported</c>。</summary>
    /// <param name="command">分析命令。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<AnalysisStreamEventDto> AnalyzeStreamingAsync(
        AnalyzeTrafficCommand command,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Scope is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.invalid_scope", "分析范围不能为空。"));
        }

        if (command.MaxInsights is < 1 or > 200)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.invalid_max_insights", "MaxInsights 必须在 1~200 之间。"));
        }

        ValidateScope(command.Scope);

        var request = new AnalysisRequest(
            command.Kind,
            command.Scope,
            command.PlaybookId,
            command.OfflineOnly,
            MaxInsights: command.MaxInsights,
            TimeBudget: command.TimeBudget);

        var index = 0;
        await foreach (var evt in _analysis.AnalyzeStreamingAsync(request, ct).WithCancellation(ct).ConfigureAwait(false))
        {
            if (evt.Insight is { } insight)
            {
                index++;
                if (_bus is not null)
                {
                    // 订阅者异常由总线隔离，不打断事件流。
                    await _bus.PublishAsync(new AnalysisInsightStreamed(index, insight), ct).ConfigureAwait(false);
                }
            }

            yield return new AnalysisStreamEventDto(evt.Kind, evt.Insight, evt.Text, evt.Progress, evt.Warning, evt.Error?.Code);
        }
    }

    /// <summary>
    /// 提交洞察反馈（F113 / §12.6）：洞察 Id 为空由服务抛 <c>Validation</c>（`analysis.invalid_insight`），
    /// 经执行器转失败结果；成功回传已记录的反馈类型。只落存储与排序先验，不训练模型。
    /// </summary>
    /// <param name="command">反馈命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AnalysisFeedback>> SubmitInsightFeedbackAsync(SubmitInsightFeedbackCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "submit-insight-feedback",
            async token =>
            {
                await _analysis.RecordFeedbackAsync(command.InsightId, command.SessionId, command.Feedback, token).ConfigureAwait(false);
                return Result<AnalysisFeedback>.Success(command.Feedback);
            },
            ct);
    }

    /// <summary>
    /// 解释某包某字段（F111 / §12.6）：包不存在由服务抛 <c>NotFound</c>、字段名为空抛 <c>Validation</c>，
    /// 经执行器统一转为失败结果；成功返回 <see cref="AnalysisInsightDto"/>（必带该字段证据）。
    /// </summary>
    /// <param name="command">字段解释命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AnalysisInsightDto>> ExplainFieldAsync(ExplainFieldCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "explain-field",
            async token =>
            {
                var insight = await _analysis.ExplainFieldAsync(command.PacketId, command.FilterName, null, token).ConfigureAwait(false);
                return Result<AnalysisInsightDto>.Success(ToDto(insight));
            },
            ct);
    }

    /// <summary>
    /// 范围校验（F97 / §12.6）：`MaxItems ∈ [1,200]`；`Packet` / `SelectedPackets` 必带 `PacketIds`，
    /// `Exchange` 必带 `ExchangeIds`，`Flow` / `FlowSet` 必带 `FlowIds`，`FilterResult` 必带可编译的表达式，
    /// `Session` 必带会话 Id。只校验不归一（不做范围求值与条目裁剪，归引擎）。
    /// </summary>
    private void ValidateScope(AnalysisScope scope)
    {
        if (scope.MaxItems is < 1 or > 200)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.invalid_max_items", "MaxItems 必须在 1~200 之间。"));
        }

        switch (scope.Kind)
        {
            case AnalysisScopeKind.Packet:
            case AnalysisScopeKind.SelectedPackets:
                RequireIds(scope.PacketIds, "PacketIds");
                break;
            case AnalysisScopeKind.Exchange:
                RequireIds(scope.ExchangeIds, "ExchangeIds");
                break;
            case AnalysisScopeKind.Flow:
            case AnalysisScopeKind.FlowSet:
                RequireIds(scope.FlowIds, "FlowIds");
                break;
            case AnalysisScopeKind.FilterResult:
                if (string.IsNullOrWhiteSpace(scope.FilterExpression))
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.invalid_filter", "过滤结果范围必须带过滤器表达式。"));
                }

                var compiled = _filters.Compile(scope.FilterExpression);
                if (!compiled.IsSuccess)
                {
                    throw new NetLensException(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.analysis.invalid_filter",
                        $"过滤器表达式无法编译：{compiled.Error?.Message}"));
                }

                break;
            case AnalysisScopeKind.Session:
                if (scope.SessionId is not > 0)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.invalid_scope", "会话范围必须带会话 Id。"));
                }

                break;
            default:
                break;
        }
    }

    private static void RequireIds(IReadOnlyList<long>? ids, string field)
    {
        if (ids is null || ids.Count == 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.analysis.scope_missing_ids", $"范围 {field} 不能为空。"));
        }
    }

    private static AnalysisInsightDto ToDto(AnalysisInsight insight) => new(
        insight.Id,
        insight.Kind,
        insight.Severity,
        insight.Title,
        insight.Summary,
        insight.RootCause,
        insight.SuggestedFix,
        insight.Confidence,
        insight.Evidence,
        insight.Engine,
        insight.ModelId,
        insight.At);
}
