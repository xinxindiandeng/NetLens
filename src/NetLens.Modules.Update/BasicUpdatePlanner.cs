namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 更新计划生成（纯计算最小实现；主文档 §3.8.2）：按模式/组件清单汇总下载量与磁盘需求、是否需重启/可热插拔。
/// 说明：环境阻塞项由 <see cref="IUpdateSafetyEvaluator"/> 追加，本类只产出基础计划。
/// </summary>
public sealed class BasicUpdatePlanner : IUpdatePlanner
{
    private readonly IClock _clock;

    /// <summary>创建计划器。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public BasicUpdatePlanner(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <inheritdoc />
    public UpdatePlan CreatePlan(ReleaseInfo release, UpdateEnvironmentSnapshot env, UpdateSettings settings, UpdateApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(options);

        var manifest = release.Manifest;
        var allComponents = manifest?.Components ?? [];
        var requested = options.ComponentIds;
        IReadOnlyList<UpdateComponentEntry> components = requested is null || requested.Count == 0
            ? allComponents
            : [.. allComponents.Where(component => requested.Contains(component.ComponentId, StringComparer.Ordinal))];
        IReadOnlyList<UpdateFileEntry> files = manifest?.Files ?? [];
        var warnings = new List<string>();
        if (manifest is null)
        {
            warnings.Add("发布缺少更新清单：文件列表为空，计划仅按资产估算。");
        }
        else if (requested is { Count: > 0 } && components.Count != requested.Count)
        {
            warnings.Add("部分请求组件不在清单中，已忽略。");
        }

        var downloadBytes = ResolveDownloadBytes(release, components, files, options.Mode);
        var requiredDisk = downloadBytes + files.Sum(static file => Math.Max(0, file.Size));
        var requiresRestart = options.Mode is UpdateApplyMode.Overwrite or UpdateApplyMode.RestartRequired;
        var canHotSwap = options.Mode == UpdateApplyMode.HotSwap
            && components.Count > 0
            && components.All(static component => component.HotSwap is not (HotSwapMode.None or HotSwapMode.RestartRequired));
        return new UpdatePlan(
            Guid.NewGuid(),
            release.Version,
            options.Mode,
            components,
            files,
            downloadBytes,
            requiredDisk,
            requiresRestart,
            canHotSwap,
            [],
            warnings,
            _clock.UtcNow);
    }

    /// <inheritdoc />
    public UpdatePlan Replan(UpdatePlan plan, UpdateEnvironmentSnapshot env)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(env);
        // 环境阻塞项由安全门禁在每次应用前重新评估；基础计划字段不变。
        return plan;
    }

    private static long ResolveDownloadBytes(
        ReleaseInfo release,
        IReadOnlyList<UpdateComponentEntry> components,
        IReadOnlyList<UpdateFileEntry> files,
        UpdateApplyMode mode)
    {
        var assets = release.Assets;
        if (assets.Count > 0)
        {
            var wanted = mode switch
            {
                UpdateApplyMode.Partial or UpdateApplyMode.HotSwap => new[] { UpdateAssetKind.Package, UpdateAssetKind.Delta },
                _ => new[] { UpdateAssetKind.Package },
            };
            var matched = assets.Where(asset => wanted.Contains(asset.Kind)).Sum(static asset => Math.Max(0, asset.Size));
            if (matched > 0)
            {
                return matched;
            }
        }

        var byComponent = components.Sum(static component => Math.Max(0, component.SizeBytes));
        return byComponent > 0 ? byComponent : files.Sum(static file => Math.Max(0, file.Size));
    }
}
