namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Session;

/// <summary>用例：列出全部会话。</summary>
public sealed class ListSessionsUseCase
{
    private readonly SessionService _sessions;
    private readonly UseCaseRunner _runner;

    /// <summary>构造会话列表用例。</summary>
    public ListSessionsUseCase(SessionService sessions, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(runner);
        _sessions = sessions;
        _runner = runner;
    }

    /// <summary>执行查询。</summary>
    public Task<Result<IReadOnlyList<SessionDto>>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync<IReadOnlyList<SessionDto>>(
            "list-sessions",
            async token =>
            {
                var infos = await _sessions.ListAsync(token).ConfigureAwait(false);
                var list = new List<SessionDto>(infos.Count);
                foreach (var info in infos)
                {
                    list.Add(DtoMapper.ToDto(info));
                }

                return Result<IReadOnlyList<SessionDto>>.Success(list);
            },
            ct);
}
