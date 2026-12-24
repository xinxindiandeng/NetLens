namespace NetLens.Modules.Capture;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 目标进程解析器（<see cref="AppScopeFilter"/> 的内部协作者）：维护进程快照与目标 PID 集合，并按需描述单个 PID。
/// 周期刷新优先使用轻量列表（仅名称/父 PID），含路径目标时回退完整列表；
/// 短命进程在连接表命中 PID 后可通过 <see cref="IApplicationCatalog.TryDescribe"/> 单进程读取判定归属，无需等待周期刷新；
/// 已解析过的进程快照保留短 TTL，进程退出后仍可用于归属尾部包。
/// 线程不安全：由抓包读取循环独占使用。
/// </summary>
internal sealed class AppProcessResolver
{
    private const long KnownProcessTtlMs = 60_000;
    private const long RefreshRetryMs = 500;

    private readonly IApplicationCatalog _catalog;
    private readonly long _intervalMs;
    private AppCaptureScope _scope;
    private bool _hasPathTarget;
    private bool _hasPinnedTarget;
    private readonly Dictionary<int, KnownProcess> _known = [];
    private readonly RetryGate<int> _refreshRetries = new(RefreshRetryMs);
    private Dictionary<int, RunningProcessInfo> _processes = [];
    private HashSet<int> _targetPids = [];
    private long _nextRefreshAt = long.MinValue;

    /// <summary>构造目标进程解析器。</summary>
    /// <param name="scope">不可变的应用目标范围。</param>
    /// <param name="catalog">运行中进程目录。</param>
    /// <param name="intervalMs">周期刷新间隔（毫秒）。</param>
    public AppProcessResolver(AppCaptureScope scope, IApplicationCatalog catalog, long intervalMs)
    {
        _scope = scope;
        _catalog = catalog;
        _intervalMs = intervalMs;
        UpdateTargetFlags(scope);
    }

    /// <summary>当前生效的应用抓包范围（由读取线程与热更新线程共享的不可变引用）。</summary>
    public AppCaptureScope Scope => Volatile.Read(ref _scope);

    private static IEnumerable<AppCaptureTarget> AllTargets(AppCaptureScope scope)
    {
        foreach (var target in scope.Targets)
        {
            yield return target;
        }

        if (scope.Excludes is not { Count: > 0 } excludes)
        {
            yield break;
        }

        foreach (var target in excludes)
        {
            yield return target;
        }
    }

    /// <summary>当前生效的目标 PID 集合（最近一次刷新结果；诊断/测试用）。</summary>
    public IReadOnlyCollection<int> TargetPids => _targetPids;

    /// <summary>
    /// 热替换应用抓包范围（原子写引用并标记下次判定强制刷新；不触碰进程快照/目标集合，
    /// 因而可在抓包读取线程之外调用）。新范围对后续包生效，已有包与序号不变。
    /// </summary>
    /// <param name="scope">新的不可变应用抓包范围。</param>
    public void UpdateScope(AppCaptureScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Volatile.Write(ref _scope, scope);
        // 置为“立即到期”：下一次 RefreshIfDue/Evaluate 用新范围重建目标 PID 集合。
        Volatile.Write(ref _nextRefreshAt, long.MinValue);
    }

    /// <summary>到达刷新间隔时刷新进程快照与目标集合。</summary>
    /// <param name="now">当前单调毫秒时间。</param>
    public void RefreshIfDue(long now)
    {
        if (now >= Volatile.Read(ref _nextRefreshAt))
        {
            Refresh(now);
        }
    }

    /// <summary>立即刷新进程快照与目标集合（失败时保留上一次结果）。</summary>
    /// <param name="now">当前单调毫秒时间。</param>
    public void Refresh(long now)
    {
        var scope = Volatile.Read(ref _scope);
        UpdateTargetFlags(scope);
        try
        {
            var list = _hasPathTarget ? _catalog.ListProcesses() : _catalog.ListProcessesBasic();
            var processes = new Dictionary<int, RunningProcessInfo>(list.Count);
            foreach (var process in list)
            {
                if (process.Pid > 0)
                {
                    processes[process.Pid] = process;
                }
            }

            var targets = BuildTargets(scope, processes, now);
            foreach (var process in processes.Values)
            {
                Remember(process, now);
            }

            _processes = processes;
            _targetPids = targets;
            PruneKnown(now);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 进程快照失败：保留上一次目标集合，避免瞬时故障把目标清空导致整段流量被丢弃。
        }
        finally
        {
            // 刷新期间范围又被热替换时不覆盖“立即刷新”标记：下一次判定将按新范围重建。
            if (ReferenceEquals(scope, Volatile.Read(ref _scope)))
            {
                Volatile.Write(ref _nextRefreshAt, now + _intervalMs);
            }
        }
    }

    /// <summary>按 PID 解析进程信息（当前快照 → 近期缓存 → 单进程按需读取）；未知返回 <c>null</c>。</summary>
    /// <param name="pid">进程 ID。</param>
    /// <param name="now">当前单调毫秒时间。</param>
    public RunningProcessInfo? Resolve(int pid, long now)
    {
        if (pid <= 0)
        {
            return null;
        }

        if (_processes.TryGetValue(pid, out var live))
        {
            if (_known.TryGetValue(pid, out var known) && SameInstance(known.Process, live) &&
                known.Process.Path is not null && (!_hasPinnedTarget || known.Process.StartTimeUtc is not null))
            {
                return known.Process;
            }

            var described = EnsureDescribed(live, now);
            Remember(described, now);
            return described;
        }

        if (_known.TryGetValue(pid, out var cached) && now - cached.AtMs < KnownProcessTtlMs)
        {
            return cached.Process;
        }

        var fresh = TryDescribe(pid);
        if (fresh is not null)
        {
            _known[pid] = new KnownProcess(fresh, now);
        }

        return fresh;
    }

    /// <summary>
    /// 尝试把 PID 解析为“属于目标范围”的进程：先按缓存/按需读取判定，仍未知（或子进程树中的新进程未入快照）时
    /// 限频强制刷新一次再判定（同一 PID 500ms 内最多刷新一次）。
    /// </summary>
    /// <param name="pid">连接归属命中的 PID。</param>
    /// <param name="now">当前单调毫秒时间。</param>
    /// <param name="process">命中时的进程快照。</param>
    public bool TryResolveTarget(int pid, long now, out RunningProcessInfo? process)
    {
        process = null;
        if (pid <= 0)
        {
            return false;
        }

        // 热更新目标后首次判定先刷新：否则旧目标集合会把已移除目标/新排除项的包误保留。
        RefreshIfDue(now);
        var scope = Volatile.Read(ref _scope);
        var candidate = Resolve(pid, now);
        if (candidate is not null && IsTarget(scope, candidate))
        {
            process = candidate;
            return true;
        }

        var unknown = candidate is null;
        var missingChild = scope.IncludeChildren && !_targetPids.Contains(pid) && !_processes.ContainsKey(pid);
        if ((!unknown && !missingChild) || !_refreshRetries.TryEnter(pid))
        {
            return false;
        }

        Refresh(now);
        scope = Volatile.Read(ref _scope);
        candidate = Resolve(pid, now);
        if (candidate is null || !IsTarget(scope, candidate))
        {
            return false;
        }

        process = candidate;
        return true;
    }

    private HashSet<int> BuildTargets(AppCaptureScope scope, Dictionary<int, RunningProcessInfo> processes, long now)
    {
        var targets = new HashSet<int>();
        foreach (var target in scope.Targets)
        {
            if (target.IsPinned)
            {
                if (processes.TryGetValue(target.Pid!.Value, out var pinned))
                {
                    pinned = EnsureDescribed(pinned, now);
                    processes[pinned.Pid] = pinned;
                    if (!AppTargetMatcher.IsExcluded(scope, pinned) && AppTargetMatcher.MatchesPinned(target, pinned))
                    {
                        targets.Add(pinned.Pid);
                    }
                }

                continue;
            }

            foreach (var process in processes.Values)
            {
                if (!AppTargetMatcher.IsExcluded(scope, process) && AppTargetMatcher.MatchesIdentity(target, process))
                {
                    targets.Add(process.Pid);
                }
            }
        }

        if (scope.IncludeChildren && targets.Count > 0)
        {
            AppTargetMatcher.ExpandChildren(processes, targets, process => AppTargetMatcher.IsExcluded(scope, process));
        }

        // 排除优先兜底：任何被排除的进程都不允许留在目标集合中。
        if (scope.HasExcludes)
        {
            targets.RemoveWhere(pid => !processes.TryGetValue(pid, out var process) || AppTargetMatcher.IsExcluded(scope, process));
        }

        return targets;
    }

    private bool IsTarget(AppCaptureScope scope, RunningProcessInfo process) =>
        !AppTargetMatcher.IsExcluded(scope, process) &&
        (_targetPids.Contains(process.Pid) || AppTargetMatcher.MatchesScope(scope, process));

    private void UpdateTargetFlags(AppCaptureScope scope)
    {
        var hasPath = false;
        var hasPinned = false;
        foreach (var target in AllTargets(scope))
        {
            hasPath |= !string.IsNullOrEmpty(target.Path);
            hasPinned |= target.IsPinned;
        }

        _hasPathTarget = hasPath;
        _hasPinnedTarget = hasPinned;
    }

    private RunningProcessInfo EnsureDescribed(RunningProcessInfo process, long now)
    {
        if (process.Path is not null && (!_hasPinnedTarget || process.StartTimeUtc is not null))
        {
            return process;
        }

        var described = TryDescribe(process.Pid);
        if (described is null)
        {
            return process;
        }

        var merged = process with
        {
            Name = string.IsNullOrWhiteSpace(process.Name) ? described.Name : process.Name,
            Path = described.Path ?? process.Path,
            StartTimeUtc = described.StartTimeUtc ?? process.StartTimeUtc,
        };
        _known[process.Pid] = new KnownProcess(merged, now);
        return merged;
    }

    private RunningProcessInfo? TryDescribe(int pid)
    {
        try
        {
            return _catalog.TryDescribe(pid);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void Remember(RunningProcessInfo process, long now)
    {
        if (_known.TryGetValue(process.Pid, out var known) && SameInstance(known.Process, process))
        {
            var merged = process with
            {
                Name = string.IsNullOrWhiteSpace(process.Name) ? known.Process.Name : process.Name,
                Path = process.Path ?? known.Process.Path,
                StartTimeUtc = process.StartTimeUtc ?? known.Process.StartTimeUtc,
            };
            _known[process.Pid] = new KnownProcess(merged, now);
            return;
        }

        _known[process.Pid] = new KnownProcess(process, now);
    }

    private void PruneKnown(long now)
    {
        if (_known.Count == 0)
        {
            return;
        }

        List<int>? expired = null;
        foreach (var pair in _known)
        {
            if (now - pair.Value.AtMs >= KnownProcessTtlMs)
            {
                (expired ??= []).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var pid in expired)
        {
            _known.Remove(pid);
        }
    }

    private static bool SameInstance(RunningProcessInfo left, RunningProcessInfo right)
    {
        if (left.StartTimeUtc is { } a && right.StartTimeUtc is { } b &&
            Math.Abs(a.UtcTicks - b.UtcTicks) > TimeSpan.TicksPerSecond * 2)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(left.Name) || string.IsNullOrWhiteSpace(right.Name) ||
               string.Equals(
                   AppIdentityFactory.NormalizeName(left.Name),
                   AppIdentityFactory.NormalizeName(right.Name),
                   StringComparison.Ordinal);
    }

    private readonly record struct KnownProcess(RunningProcessInfo Process, long AtMs);
}
