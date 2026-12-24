namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;

/// <summary>应用抓包汇总查询：会话 ID 与是否包含实例明细。</summary>
/// <param name="SessionId">会话 ID（正整数）。</param>
/// <param name="IncludeInstances">是否包含按 PID 的实例明细。</param>
public sealed record GetAppCaptureSummaryQuery(long SessionId, bool IncludeInstances = false);

/// <summary>用例：按会话汇总应用维度归属（包数/字节/流数/置信度/实例明细 + 总体未归属率），只读。</summary>
public sealed class GetAppCaptureSummaryUseCase
{
    private readonly AppCaptureService _apps;
    private readonly UseCaseRunner _runner;

    /// <summary>构造应用抓包汇总用例。</summary>
    public GetAppCaptureSummaryUseCase(AppCaptureService apps, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(runner);
        _apps = apps;
        _runner = runner;
    }

    /// <summary>汇总指定会话的应用归属；会话 ID 非法/不存在时返回结构化失败（Validation / NotFound）。</summary>
    public Task<Result<AppCaptureSummaryDto>> ExecuteAsync(GetAppCaptureSummaryQuery? query, CancellationToken ct) =>
        _runner.RunAsync(
            "get-app-capture-summary",
            async token =>
            {
                if (query is null || query.SessionId <= 0)
                {
                    var sessionId = query?.SessionId ?? 0;
                    return Result<AppCaptureSummaryDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_session",
                        $"会话 ID 非法：{sessionId}。"));
                }

                var summary = await _apps.SummarizeAsync(query.SessionId, query.IncludeInstances, token).ConfigureAwait(false);
                return Result<AppCaptureSummaryDto>.Success(AppCaptureMapper.ToDto(summary));
            },
            ct);
}
