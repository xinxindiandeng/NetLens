namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Query;

/// <summary>用例：列出会话内 HTTP 会话（按流重放拼装，可按方法/状态码/主机/路径过滤）。</summary>
public sealed class ListExchangesUseCase
{
    private readonly TrafficQueryService _query;
    private readonly UseCaseRunner _runner;

    /// <summary>构造列出会话用例。</summary>
    public ListExchangesUseCase(TrafficQueryService query, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(runner);
        _query = query;
        _runner = runner;
    }

    /// <summary>执行查询；会话 ID 非法返回 Validation。</summary>
    public Task<Result<IReadOnlyList<ExchangeSummaryDto>>> ExecuteAsync(ExchangeQuery query, CancellationToken ct) =>
        _runner.RunAsync(
            "list-exchanges",
            async token =>
            {
                var list = new List<ExchangeSummaryDto>();
                await foreach (var exchange in _query.QueryExchangesAsync(query, token).ConfigureAwait(false))
                {
                    list.Add(DtoMapper.ToSummary(exchange));
                }

                return Result<IReadOnlyList<ExchangeSummaryDto>>.Success(list);
            },
            ct);
}
