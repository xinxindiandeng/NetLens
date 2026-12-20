namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;

/// <summary>用例：列出当前运行中的应用进程（供 CLI <c>apps</c> 与 <c>capture --app</c> 选择）。</summary>
public sealed class ListRunningAppsUseCase
{
    private readonly ApplicationCatalogService _applications;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public ListRunningAppsUseCase(ApplicationCatalogService applications, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(runner);
        _applications = applications;
        _runner = runner;
    }

    /// <summary>执行应用枚举；能力不可用时返回 <c>Available=false</c> 的列表而非失败。</summary>
    public Task<Result<RunningAppListDto>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-running-apps",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var listing = _applications.List();
                var items = listing.Processes.Count == 0
                    ? (IReadOnlyList<RunningAppDto>)Array.Empty<RunningAppDto>()
                    : [.. listing.Processes.Select(DtoMapper.ToDto)];
                return Task.FromResult(Result<RunningAppListDto>.Success(new RunningAppListDto(items, listing.Available, listing.UnavailableReason)));
            },
            ct);
}
