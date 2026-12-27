namespace NetLens.Application.UseCases;

using System.Runtime.CompilerServices;
using NetLens.Application.Dto;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Analysis;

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

/// <summary>
/// 用例：包分析（§12.6 <c>AnalyzeTrafficUseCase</c>）。本轮只落流式入口（F109）：校验参数 → 交
/// <see cref="PacketAnalysisService.AnalyzeStreamingAsync"/> → 每条洞察投影 DTO 并经
/// <see cref="IAppEventBus"/> 发布 <see cref="AnalysisInsightStreamed"/>，进度 / 增量 / 警告 / 结束原样透传。
/// 一次性 <c>AnalyzeAsync</c> 与解释字段 / 反馈 / 应用洞察命令尚未接入。
/// </summary>
public sealed class AnalyzeTrafficUseCase
{
    private readonly PacketAnalysisService _analysis;
    private readonly IAppEventBus? _bus;

    /// <summary>构造用例。</summary>
    /// <param name="analysis">包分析服务门面。</param>
    /// <param name="bus">应用事件总线（可空；有则逐条发布洞察事件）。</param>
    public AnalyzeTrafficUseCase(PacketAnalysisService analysis, IAppEventBus? bus = null)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        _analysis = analysis;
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
}
