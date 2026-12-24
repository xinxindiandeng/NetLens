namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;

/// <summary>归属诊断查询：会话 ID（可空）与流归属表快照条数。</summary>
/// <param name="SessionId">会话 ID（可空；<c>null</c> 表示仅做静态环境诊断；非空时必须为正整数）。</param>
/// <param name="TopFlows">流归属表快照最多返回条数（默认 20；0–200，超出由服务层截断）。</param>
public sealed record GetAttributionDiagnosticsQuery(long? SessionId = null, int TopFlows = 20);

/// <summary>
/// 用例：读取归属诊断（只读）—平台/抓包路径、组件可用性、活动过滤计数、未归属率、流归属表快照与建议。
/// 不修改抓包范围、不写会话数据、不展示包载荷；会话 ID 非法返回结构化失败（Validation）。
/// </summary>
public sealed class GetAttributionDiagnosticsUseCase
{
    private readonly AppCaptureService _apps;
    private readonly UseCaseRunner _runner;

    /// <summary>构造归属诊断用例。</summary>
    /// <param name="apps">应用抓包编排服务（归属诊断数据来源）。</param>
    /// <param name="runner">用例执行器（计时与日志）。</param>
    public GetAttributionDiagnosticsUseCase(AppCaptureService apps, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(runner);
        _apps = apps;
        _runner = runner;
    }

    /// <summary>读取归属诊断；会话 ID 非法/不存在时返回结构化结果（不抛异常）。</summary>
    /// <param name="query">查询条件（可空表示静态环境诊断、TopFlows 默认 20）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AttributionDiagnosticsReportDto>> ExecuteAsync(GetAttributionDiagnosticsQuery? query, CancellationToken ct) =>
        _runner.RunAsync(
            "get-attribution-diagnostics",
            async token =>
            {
                var sessionId = query?.SessionId;
                if (sessionId is <= 0)
                {
                    return Result<AttributionDiagnosticsReportDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_session",
                        $"会话 ID 非法：{sessionId ?? 0}。"));
                }

                var topFlows = query?.TopFlows ?? 20;
                var diagnostics = await _apps.GetDiagnosticsAsync(sessionId, topFlows, token).ConfigureAwait(false);
                return Result<AttributionDiagnosticsReportDto>.Success(AppCaptureMapper.ToDto(diagnostics));
            },
            ct);
}
