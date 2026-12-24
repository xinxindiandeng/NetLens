namespace NetLens.Modules.Capture;

using NetLens.Kernel.Models;

/// <summary>应用目标匹配与子进程树展开（从 <see cref="AppScopeFilter"/> 抽出的纯函数）。</summary>
internal static class AppTargetMatcher
{
    private const int MaxChildDepth = 8;

    /// <summary>固定实例匹配：PID 相同且启动时间误差不超过 2 秒（拦截 PID 复用）。</summary>
    public static bool MatchesPinned(AppCaptureTarget target, RunningProcessInfo process)
    {
        if (target.Pid != process.Pid)
        {
            return false;
        }

        if (target.StartTimeUtcTicks is not { } expected)
        {
            return true;
        }

        // 启动时间校验拦截 PID 复用：取不到启动时间的进程不视为同一实例。
        return process.StartTimeUtc is { } actual &&
               Math.Abs(actual.UtcTicks - expected) <= TimeSpan.TicksPerSecond * 2;
    }

    /// <summary>身份目标匹配：优先规范化完整路径，其次去扩展名小写名称（覆盖未来新实例）。</summary>
    public static bool MatchesIdentity(AppCaptureTarget target, RunningProcessInfo process)
    {
        if (!string.IsNullOrEmpty(target.Path))
        {
            return AppIdentityFactory.TryNormalizePath(process.Path) is { } normalized &&
                   string.Equals(normalized, target.Path, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrEmpty(target.Name))
        {
            return string.Equals(
                AppIdentityFactory.NormalizeName(process.Name),
                target.Name,
                StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>判断进程是否命中排除项（固定实例按 PID+启动时间；身份目标按路径或名称）。</summary>
    public static bool IsExcluded(AppCaptureScope scope, RunningProcessInfo process)
    {
        var excludes = scope.Excludes;
        if (excludes is null || excludes.Count == 0)
        {
            return false;
        }

        foreach (var target in excludes)
        {
            if (target.IsPinned ? MatchesPinned(target, process) : MatchesIdentity(target, process))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>判断进程是否属于范围内目标（排除优先：命中排除项直接判否）。</summary>
    public static bool MatchesScope(AppCaptureScope scope, RunningProcessInfo process)
    {
        if (IsExcluded(scope, process))
        {
            return false;
        }

        foreach (var target in scope.Targets)
        {
            if (target.IsPinned)
            {
                if (MatchesPinned(target, process))
                {
                    return true;
                }
            }
            else if (MatchesIdentity(target, process))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 按 ParentPid 展开目标进程的后代（最多 8 层）。
    /// <paramref name="isBlocked"/> 非空时，被判定为排除目标的进程不加入目标集合，且不穿过它继续展开其后代（排除优先）。
    /// </summary>
    public static void ExpandChildren(
        Dictionary<int, RunningProcessInfo> processes,
        HashSet<int> targets,
        Func<RunningProcessInfo, bool>? isBlocked = null)
    {
        var frontier = new List<int>(targets);
        for (var depth = 0; depth < MaxChildDepth && frontier.Count > 0; depth++)
        {
            var next = new List<int>();
            foreach (var process in processes.Values)
            {
                if (targets.Contains(process.Pid) || process.ParentPid <= 0 || !frontier.Contains(process.ParentPid))
                {
                    continue;
                }

                if (isBlocked is not null && isBlocked(process))
                {
                    continue;
                }

                targets.Add(process.Pid);
                next.Add(process.Pid);
            }

            frontier = next;
        }
    }
}
