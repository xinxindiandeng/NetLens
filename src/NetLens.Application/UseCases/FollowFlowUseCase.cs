namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Follow;

/// <summary>用例：追踪指定流（TCP 双向重组文本 / UDP 数据报），按需重放解析。</summary>
public sealed class FollowFlowUseCase
{
    private readonly FollowStreamService _follow;
    private readonly UseCaseRunner _runner;

    /// <summary>构造追踪流用例。</summary>
    public FollowFlowUseCase(FollowStreamService follow, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(runner);
        _follow = follow;
        _runner = runner;
    }

    /// <summary>执行追踪；流不存在返回 NotFound（<c>follow.flow.not_found</c>）。</summary>
    public Task<Result<FollowStreamDto>> ExecuteAsync(long sessionId, long flowId, FollowOptions? options, CancellationToken ct) =>
        _runner.RunAsync(
            "follow-flow",
            async token =>
            {
                var result = await _follow.FollowAsync(sessionId, flowId, options, token).ConfigureAwait(false);
                return Result<FollowStreamDto>.Success(DtoMapper.ToDto(result));
            },
            ct);
}
