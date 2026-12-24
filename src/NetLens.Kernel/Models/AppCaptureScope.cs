namespace NetLens.Kernel.Models;

/// <summary>按应用抓包时的单个目标（主文档 §21.2）：</summary>
/// <remarks>
/// <list type="bullet">
/// <item><description><b>固定实例</b>（<see cref="Pid"/> 非空）：只匹配该 PID，且用 <see cref="StartTimeUtcTicks"/> 拦截 PID 复用；进程退出后不再匹配。</description></item>
/// <item><description><b>应用身份</b>（<see cref="Pid"/> 为空）：按 <see cref="Name"/>（名称目标）或 <see cref="Path"/>（路径目标）匹配全部实例，
/// 抓包期间新启动的同名/同路径实例自动纳入（未来新实例）。</description></item>
/// </list>
/// </remarks>
/// <param name="AppId">应用身份（由 <see cref="AppIdentityFactory"/> 生成，唯一主键）。</param>
/// <param name="Name">名称目标：规范化后的进程名（不含 <c>.exe</c>，小写）；路径/固定实例目标可为空。</param>
/// <param name="Path">路径目标：规范化小写完整路径；名称/固定实例目标可为空。</param>
/// <param name="Pid">固定实例的 PID；为空表示按应用身份匹配（含未来新实例）。</param>
/// <param name="StartTimeUtcTicks">固定实例的启动时间（UTC ticks），用于校验 PID 未被复用。</param>
/// <param name="Label">用户输入的选择器原文（展示与错误提示用）。</param>
public sealed record AppCaptureTarget(
    string AppId,
    string? Name = null,
    string? Path = null,
    int? Pid = null,
    long? StartTimeUtcTicks = null,
    string? Label = null)
{
    /// <summary>是否为固定进程实例目标。</summary>
    public bool IsPinned => Pid.HasValue;

    /// <summary>面向用户的显示名（选择器原文 → 进程名 → 路径 → PID）。</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Label)
        ? Label!
        : !string.IsNullOrWhiteSpace(Name) ? Name! : Path ?? $"pid:{Pid}";
}

/// <summary>应用定向抓包范围（不可变；由应用层解析选择器生成，服务/模块只读消费）。</summary>
/// <param name="Targets">至少一个目标；为空表示未启用应用范围。</param>
/// <param name="IncludeChildren">是否包含所选目标的子进程树（深度 ≤8，子进程自身退出/新建按快照刷新）。</param>
/// <param name="Excludes">
/// 排除目标（排除优先）：命中排除项的进程不会进入目标集合，且子进程树展开不穿过被排除进程；
/// 为空表示无排除项。
/// </param>
public sealed record AppCaptureScope(
    IReadOnlyList<AppCaptureTarget> Targets,
    bool IncludeChildren = false,
    IReadOnlyList<AppCaptureTarget>? Excludes = null)
{
    /// <summary>空范围（不启用应用过滤）。</summary>
    public static AppCaptureScope Empty { get; } = new(Array.Empty<AppCaptureTarget>());

    /// <summary>是否未指定任何目标。</summary>
    public bool IsEmpty => Targets is null || Targets.Count == 0;

    /// <summary>是否存在排除项。</summary>
    public bool HasExcludes => Excludes is { Count: > 0 };
}
