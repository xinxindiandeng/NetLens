namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Filtering;
using NetLens.Services.Query;

/// <summary>用例：按序号游标分页查询会话内的包（可选显示过滤器表达式）。</summary>
public sealed class QueryPacketsUseCase
{
    private readonly TrafficQueryService _query;
    private readonly UseCaseRunner _runner;
    private readonly FilterSearchService _filters;

    /// <summary>构造包查询用例（显示过滤器经 <see cref="FilterSearchService"/> 编译）。</summary>
    public QueryPacketsUseCase(TrafficQueryService query, UseCaseRunner runner, FilterSearchService? filters = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(runner);
        _query = query;
        _runner = runner;
        _filters = filters ?? new FilterSearchService();
    }

    /// <summary>执行分页查询（不带过滤器）。</summary>
    public Task<Result<PacketPageDto>> ExecuteAsync(long sessionId, long? afterSequence, int limit, CancellationToken ct) =>
        ExecuteAsync(sessionId, afterSequence, limit, null, ct);

    /// <summary>执行分页查询（多取一条用于判断是否还有下一页）；过滤器语法错误返回 Validation 失败。</summary>
    public Task<Result<PacketPageDto>> ExecuteAsync(long sessionId, long? afterSequence, int limit, string? filterExpression, CancellationToken ct) =>
        _runner.RunAsync(
            "query-packets",
            async token =>
            {
                if (sessionId <= 0)
                {
                    return Result<PacketPageDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.query.invalid_session", $"会话 ID 非法：{sessionId}。"));
                }

                ICompiledFilter? filter = null;
                if (!string.IsNullOrWhiteSpace(filterExpression))
                {
                    var compiled = _filters.Compile(filterExpression);
                    if (!compiled.IsSuccess)
                    {
                        return Result<PacketPageDto>.Failure(compiled.Error!);
                    }

                    filter = compiled.Value;
                }

                var effective = Math.Clamp(limit, 1, PacketQuery.MaxLimit);
                var probe = Math.Min(effective + 1, PacketQuery.MaxLimit);
                var rows = new List<PacketRowDto>(effective);
                long? last = afterSequence;
                var hasMore = false;
                await foreach (var record in _query.QueryPacketsAsync(new PacketQuery(sessionId, afterSequence, probe), filter, token).ConfigureAwait(false))
                {
                    if (rows.Count == effective)
                    {
                        hasMore = true;
                        break;
                    }

                    rows.Add(DtoMapper.ToRow(record, _query.ReadHttpSummary(record)));
                    last = record.Sequence;
                }

                var page = new PacketPageDto(sessionId, rows, rows.Count == 0 ? afterSequence : last, hasMore);
                return Result<PacketPageDto>.Success(page);
            },
            ct);
}
