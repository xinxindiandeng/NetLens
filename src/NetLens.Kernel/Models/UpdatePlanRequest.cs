namespace NetLens.Kernel.Models;

/// <summary>生成更新计划的请求参数（主文档 §5 <c>UpdateService.PlanAsync</c>）。</summary>
/// <param name="Release">目标发布（可空表示使用已检查到的最新发布）。</param>
/// <param name="Mode">期望的应用模式（空表示自动选择）。</param>
/// <param name="ComponentIds">目标组件 ID（空表示全部）。</param>
/// <param name="IncludePrerelease">是否包含预发布。</param>
public sealed record UpdatePlanRequest(
    ReleaseInfo? Release,
    UpdateApplyMode? Mode = null,
    IReadOnlyList<string>? ComponentIds = null,
    bool IncludePrerelease = false);
