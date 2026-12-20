namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Query;

/// <summary>用例：查看单条 HTTP 会话详情（请求/响应头与正文预览、时序、连接端点）。</summary>
public sealed class GetExchangeDetailUseCase
{
    private readonly TrafficQueryService _query;
    private readonly UseCaseRunner _runner;

    /// <summary>构造会话详情用例。</summary>
    public GetExchangeDetailUseCase(TrafficQueryService query, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(runner);
        _query = query;
        _runner = runner;
    }

    /// <summary>执行查询；会话不存在返回 NotFound（<c>exchange.not_found</c>）。</summary>
    public Task<Result<ExchangeDetailDto>> ExecuteAsync(long sessionId, long exchangeId, CancellationToken ct) =>
        _runner.RunAsync(
            "get-exchange-detail",
            async token =>
            {
                var exchange = await _query.GetExchangeAsync(sessionId, exchangeId, token).ConfigureAwait(false)
                    ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "exchange.not_found", $"会话 {sessionId} 中不存在会话 {exchangeId}。"));
                return Result<ExchangeDetailDto>.Success(DtoMapper.ToDetail(exchange));
            },
            ct);
}
