namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Statistics;

/// <summary>查询会话统计的查询参数。</summary>
/// <param name="SessionId">会话 ID。</param>
public sealed record GetTrafficStatsQuery(long SessionId);

/// <summary>用例：会话流量统计查询（§6.1 <c>GetTrafficStatsUseCase</c>）；只读委托 <see cref="StatisticsService"/> 并映射 DTO。</summary>
public sealed class GetTrafficStatsUseCase
{
    private readonly StatisticsService _statistics;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="statistics">统计服务。</param>
    /// <param name="runner">用例执行器。</param>
    public GetTrafficStatsUseCase(StatisticsService statistics, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(statistics);
        ArgumentNullException.ThrowIfNull(runner);
        _statistics = statistics;
        _runner = runner;
    }

    /// <summary>查询会话统计；会话不存在返回 NotFound，会话 ID 非法返回 Validation。</summary>
    /// <param name="query">查询参数。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<SessionStatisticsDto>> GetAsync(GetTrafficStatsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _runner.RunAsync(
            "get-traffic-stats",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                if (query.SessionId <= 0)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.stats.invalid_session", "会话 ID 必须大于 0。"));
                }

                var result = await _statistics.GetSessionStatisticsAsync(query.SessionId, token).ConfigureAwait(false);
                if (!result.IsSuccess || result.Value is null)
                {
                    throw new NetLensException(result.Error ?? new ErrorInfo(ErrorKind.NotFound, "app.stats.session_not_found", $"会话不存在：{query.SessionId}。"));
                }

                return Result<SessionStatisticsDto>.Success(ToDto(result.Value));
            },
            ct);
    }

    private static SessionStatisticsDto ToDto(SessionStatistics stats) =>
        new(
            stats.SessionId,
            stats.SessionName,
            stats.PacketCount,
            stats.CapturedBytes,
            stats.OriginalBytes,
            stats.Outbound,
            stats.Inbound,
            stats.Passed,
            stats.Blocked,
            stats.Modified,
            stats.FlowCount,
            stats.ExpertTotal,
            stats.PacketsWithExperts,
            [.. stats.Protocols.Select(item => new ProtocolCountDto(item.Protocol, item.Packets, item.Bytes))],
            [.. stats.Applications.Select(item => new ProtocolCountDto(item.Protocol, item.Packets, item.Bytes))],
            [.. stats.TopSources.Select(item => new EndpointCountDto(item.Endpoint, item.Packets, item.Bytes))],
            [.. stats.TopDestinations.Select(item => new EndpointCountDto(item.Endpoint, item.Packets, item.Bytes))],
            [.. stats.LengthBuckets.Select(item => new PacketLengthBucketDto(item.Label, item.MinLength, item.MaxLength, item.Packets, item.Bytes))]);
}
