namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;

/// <summary>应用候选查询：搜索关键字、是否包含系统应用与是否仅保留有窗口的应用。</summary>
/// <param name="Search">搜索关键字（匹配 AppId / 应用名 / 路径，空表示不过滤）。</param>
/// <param name="IncludeSystem">是否包含系统目录进程；默认过滤。</param>
/// <param name="OnlyWithWindow">是否仅保留至少一个实例有可见顶层窗口的应用（近似前台过滤；不读取窗口标题与焦点）。</param>
public sealed record ListCapturableAppsQuery(
    string? Search = null,
    bool IncludeSystem = false,
    bool OnlyWithWindow = false);

/// <summary>用例：列出可抓取应用候选（按 AppIdentity 聚合多开实例），供应用选择器与 CLI <c>apps --by-app</c> 使用。</summary>
public sealed class ListCapturableAppsUseCase
{
    private readonly AppCaptureService _apps;
    private readonly UseCaseRunner _runner;

    /// <summary>构造应用候选列表用例。</summary>
    public ListCapturableAppsUseCase(AppCaptureService apps, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(runner);
        _apps = apps;
        _runner = runner;
    }

    /// <summary>按查询条件列出应用候选；目录不可用时返回 <c>Available=false</c> 的空列表而非失败。</summary>
    public Task<Result<AppCandidateListDto>> ExecuteAsync(ListCapturableAppsQuery? query, CancellationToken ct) =>
        _runner.RunAsync(
            "list-capturable-apps",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var listing = _apps.ListApps(new AppCatalogQuery(
                    query?.Search,
                    query?.IncludeSystem ?? false,
                    query?.OnlyWithWindow ?? false));
                var items = new List<AppCandidateDto>(listing.Applications.Count);
                foreach (var candidate in listing.Applications)
                {
                    items.Add(AppCaptureMapper.ToDto(candidate));
                }

                return Task.FromResult(Result<AppCandidateListDto>.Success(
                    new AppCandidateListDto(items, listing.Available, listing.UnavailableReason)));
            },
            ct);
}
