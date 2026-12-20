namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Follow;

/// <summary>用例：列出会话内的流摘要（由已存储包聚合）。</summary>
public sealed class ListFlowsUseCase
{
    private readonly FollowStreamService _follow;
    private readonly UseCaseRunner _runner;

    /// <summary>构造流列表用例。</summary>
    public ListFlowsUseCase(FollowStreamService follow, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(runner);
        _follow = follow;
        _runner = runner;
    }

    /// <summary>执行查询。</summary>
    public Task<Result<IReadOnlyList<FlowSummaryDto>>> ExecuteAsync(long sessionId, CancellationToken ct) =>
        _runner.RunAsync<IReadOnlyList<FlowSummaryDto>>(
            "list-flows",
            async token =>
            {
                var summaries = await _follow.ListFlowsAsync(sessionId, token).ConfigureAwait(false);
                var list = new List<FlowSummaryDto>(summaries.Count);
                foreach (var summary in summaries)
                {
                    list.Add(DtoMapper.ToDto(summary));
                }

                return Result<IReadOnlyList<FlowSummaryDto>>.Success(list);
            },
            ct);
}
