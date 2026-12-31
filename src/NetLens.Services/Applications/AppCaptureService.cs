namespace NetLens.Services.Applications;

using System.Globalization;
using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Services.Capture;
using NetLens.Services.Query;

/// <summary>
/// 应用抓包编排服务（§21）：把运行中进程按 AppIdentity 聚合为应用候选、把结构化选择解析为不可变
/// <see cref="AppCaptureScope"/>（支持排除项与冲突校验）、从已持久化的包归属汇总应用维度统计，
/// 以及只读组装归属诊断（组件可用性 / 活动过滤计数 / 流归属表快照）。
/// 不做进程枚举（<see cref="ApplicationCatalogService"/>）、5 元组解析或序号分配（均在模块内）。
/// </summary>
public sealed class AppCaptureService
{
    private const string Category = "NetLens.Services.Applications";
    private const int MaxDiagnosticFlows = 200;
    private const double UnattributedWarnRatio = 0.10;
    private readonly ApplicationCatalogService _catalog;
    private readonly TrafficQueryService _query;
    private readonly IClock _clock;
    private readonly ILogSink _log;
    private readonly ICaptureScopeController? _scopes;
    private readonly IAppEventBus? _events;
    private readonly CaptureScopeController? _activeFilters;
    private readonly IAttributionEnvironmentProbe _probe;
    private readonly string? _windowsDirectory;

    /// <summary>构造应用抓包服务。</summary>
    /// <param name="catalog">应用目录与选择器解析服务（进程枚举与选择器归一）。</param>
    /// <param name="query">流量查询服务（只读；用于读取会话元数据与归属统计）。</param>
    /// <param name="clock">时钟（可空；日志时间戳与诊断快照时间用）。</param>
    /// <param name="log">日志接收器（可空）。</param>
    /// <param name="scopes">应用范围控制器（会话中目标热更新用；<c>null</c> 表示宿主未提供，热更新返回结构化不可用错误）。</param>
    /// <param name="events">应用事件总线（可空；目标热更新成功后发布 <see cref="CaptureScopeChanged"/> 供目标条即时刷新）。</param>
    /// <param name="activeFilters">活动会话过滤器来源（只读诊断；<c>null</c> 表示不读取实时过滤计数与流归属表）。</param>
    /// <param name="connectionOwners">系统连接表读取器（环境探测用；<c>null</c> 时默认探测报告连接表不可用）。</param>
    /// <param name="etwOwners">ETW 归属事件源（环境探测用；<c>null</c> 时默认探测报告 ETW 不可用）。</param>
    /// <param name="probe">环境探测（可空；默认由 <paramref name="catalog"/> / <paramref name="connectionOwners"/> / <paramref name="etwOwners"/> 构造）。</param>
    public AppCaptureService(
        ApplicationCatalogService catalog,
        TrafficQueryService query,
        IClock? clock = null,
        ILogSink? log = null,
        ICaptureScopeController? scopes = null,
        IAppEventBus? events = null,
        CaptureScopeController? activeFilters = null,
        IConnectionOwnerProvider? connectionOwners = null,
        IEtwNetworkOwnerSource? etwOwners = null,
        IAttributionEnvironmentProbe? probe = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(query);
        _catalog = catalog;
        _query = query;
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
        _scopes = scopes;
        _events = events;
        _activeFilters = activeFilters;
        _probe = probe ?? new DefaultAttributionEnvironmentProbe(catalog, connectionOwners, etwOwners);
        _windowsDirectory = ResolveWindowsDirectory();
    }

    /// <summary>
    /// 列出可抓取应用候选：按 AppIdentity 聚合运行实例（多开合并），支持搜索、系统应用过滤与
    /// 「仅保留有可见顶层窗口的应用」（<see cref="AppCatalogQuery.OnlyWithWindow"/>）过滤；
    /// 候选带发布者 / 是否有窗口 / 是否管理员提升（实例级任一为真即真）。
    /// 平台目录不可用时返回 <see cref="AppCandidateListing.Available"/> 为 <c>false</c> 的空列表（不抛异常）。
    /// </summary>
    /// <param name="query">查询条件；<c>null</c> 表示默认（不含系统应用、不搜索、不限窗口）。</param>
    public AppCandidateListing ListApps(AppCatalogQuery? query = null)
    {
        var listing = _catalog.List();
        if (!listing.Available)
        {
            return new AppCandidateListing([], false, listing.UnavailableReason);
        }

        var includeSystem = query?.IncludeSystem ?? false;
        var onlyWithWindow = query?.OnlyWithWindow ?? false;
        var searchText = query?.Search;
        var search = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
        var groups = new Dictionary<string, List<RunningProcessInfo>>(StringComparer.Ordinal);
        foreach (var process in listing.Processes)
        {
            var appId = AppIdentityFactory.Create(process.Name, process.Path);
            if (!groups.TryGetValue(appId, out var instances))
            {
                instances = [];
                groups[appId] = instances;
            }

            instances.Add(process);
        }

        var candidates = new List<AppCandidate>(groups.Count);
        foreach (var pair in groups)
        {
            var instances = pair.Value;
            instances.Sort(static (left, right) => left.Pid.CompareTo(right.Pid));
            if (!includeSystem && instances.All(IsSystemProcess))
            {
                continue;
            }

            var candidate = CreateCandidate(pair.Key, instances);
            if (onlyWithWindow && !candidate.HasWindow)
            {
                continue;
            }

            if (search is not null && !MatchesSearch(candidate, search))
            {
                continue;
            }

            candidates.Add(candidate);
        }

        candidates.Sort(static (left, right) =>
        {
            var byName = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            if (byName != 0)
            {
                return byName;
            }

            var byPath = StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path);
            return byPath != 0 ? byPath : StringComparer.Ordinal.Compare(left.AppId, right.AppId);
        });
        return new AppCandidateListing(candidates, true, null);
    }

    /// <summary>
    /// 把结构化选择解析为不可变抓包范围：选择器与 AppId 合并去重、排除项同样解析、目标与排除项重叠时报错。
    /// 解析失败返回结构化错误（不抛异常）。
    /// </summary>
    /// <param name="selection">选择内容（至少包含一个选择器或 AppId）。</param>
    public Result<AppCaptureScope> BuildScope(AppCaptureSelection? selection)
    {
        var built = BuildScopeCore(selection);
        if (!built.IsSuccess)
        {
            return built;
        }

        var scope = built.Value!;
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Info,
            Category,
            LogEvents.AttributionScopeEstablished,
            $"应用范围建立：目标 {scope.Targets.Count} 个，排除 {scope.Excludes?.Count ?? 0} 个，含子进程 {scope.IncludeChildren}。"));
        return built;
    }

    /// <summary>
    /// 会话中热更新应用抓包目标：把结构化选择解析为新的不可变 <see cref="AppCaptureScope"/> 并原子替换到
    /// 进行中的抓包过滤器（不中断抓包、不改变已有包与序号；仅后续包按新范围过滤）。
    /// 会话 ID 非法/未在抓包/非按应用抓包、选择为空或冲突时返回结构化错误（不抛异常）。
    /// </summary>
    /// <param name="sessionId">会话 ID（须为正整数）。</param>
    /// <param name="selection">新的包含/排除选择（至少一个选择器或 AppId）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<AppCaptureScopeUpdate>> UpdateTargetsAsync(long sessionId, AppCaptureSelection? selection, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (sessionId <= 0)
        {
            return Result<AppCaptureScopeUpdate>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.invalid_session",
                $"会话 ID 非法：{sessionId}。"));
        }

        var built = BuildScopeCore(selection);
        if (!built.IsSuccess)
        {
            return Result<AppCaptureScopeUpdate>.Failure(built.Error!);
        }

        if (_scopes is null)
        {
            return Result<AppCaptureScopeUpdate>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.scope_unavailable",
                "当前宿主未配置应用范围控制器，无法动态更新抓包目标。",
                Hint: "请使用完整 CLI 或桌面组合根启动。"));
        }

        var updated = _scopes.UpdateScope(sessionId, built.Value!);
        if (!updated.IsSuccess)
        {
            return Result<AppCaptureScopeUpdate>.Failure(updated.Error!);
        }

        var scope = updated.Value!;
        var now = _clock.UtcNow;
        _log.Write(new LogEntry(
            now,
            LogLevel.Info,
            Category,
            LogEvents.AttributionScopeEstablished,
            $"应用范围更新：会话 {sessionId}，目标 {scope.Targets.Count} 个，排除 {scope.Excludes?.Count ?? 0} 个，含子进程 {scope.IncludeChildren}。",
            SessionId: sessionId));

        // 通知界面投影（目标条等）：范围已原子替换成功，事件只带新范围，不参与判定。
        if (_events is not null)
        {
            await _events.PublishAsync(new CaptureScopeChanged(sessionId, scope, now), CancellationToken.None).ConfigureAwait(false);
        }

        return Result<AppCaptureScopeUpdate>.Success(new AppCaptureScopeUpdate(sessionId, scope, now));
    }

    private Result<AppCaptureScope> BuildScopeCore(AppCaptureSelection? selection)
    {
        if (selection is null)
        {
            return Result<AppCaptureScope>.Failure(NoTargetError());
        }

        var targets = new List<AppCaptureTarget>();
        var targetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (selection.Selectors is { Count: > 0 } selectors)
        {
            var resolved = _catalog.ResolveScope(selectors, includeChildren: false);
            if (!resolved.IsSuccess)
            {
                return Result<AppCaptureScope>.Failure(resolved.Error!);
            }

            AddTargets(resolved.Value!.Targets, targets, targetKeys);
        }

        if (selection.AppIds is { Count: > 0 } appIds)
        {
            var resolved = ResolveAppIds(appIds);
            if (!resolved.IsSuccess)
            {
                return Result<AppCaptureScope>.Failure(resolved.Error!);
            }

            AddTargets(resolved.Value!, targets, targetKeys);
        }

        if (targets.Count == 0)
        {
            return Result<AppCaptureScope>.Failure(NoTargetError());
        }

        var excludes = new List<AppCaptureTarget>();
        var excludeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (selection.ExcludeSelectors is { Count: > 0 } excludeSelectors)
        {
            var resolved = _catalog.ResolveScope(excludeSelectors, includeChildren: false);
            if (!resolved.IsSuccess)
            {
                return Result<AppCaptureScope>.Failure(resolved.Error!);
            }

            AddTargets(resolved.Value!.Targets, excludes, excludeKeys);
        }

        if (selection.ExcludeAppIds is { Count: > 0 } excludeAppIds)
        {
            var resolved = ResolveAppIds(excludeAppIds);
            if (!resolved.IsSuccess)
            {
                return Result<AppCaptureScope>.Failure(resolved.Error!);
            }

            AddTargets(resolved.Value!, excludes, excludeKeys);
        }

        foreach (var exclude in excludes)
        {
            if (targetKeys.Contains(TargetKey(exclude)))
            {
                return Result<AppCaptureScope>.Failure(new ErrorInfo(
                    ErrorKind.Validation,
                    "capture.app.exclude_conflict",
                    $"目标与排除项冲突：{exclude.DisplayName}。",
                    Hint: "同一应用或进程实例不能同时出现在目标与排除列表中。"));
            }
        }

        var scope = new AppCaptureScope(targets, selection.IncludeChildren, excludes.Count == 0 ? null : excludes);
        return Result<AppCaptureScope>.Success(scope);
    }

    /// <summary>
    /// 汇总指定会话的应用归属（只读）：从已落库的包归属字段聚合每应用的包数/字节/流数/置信度分布与实例明细。
    /// 会话不存在抛 <see cref="NetLensException"/>（<c>capture.app.session_not_found</c>），会话 ID 非法抛
    /// <c>capture.app.invalid_session</c>；无归属数据时返回空应用列表并附提示。
    /// </summary>
    /// <param name="sessionId">会话 ID（须为正整数）。</param>
    /// <param name="includeInstances">是否包含按 PID 的实例明细。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AppCaptureSummary> SummarizeAsync(long sessionId, bool includeInstances, CancellationToken ct)
    {
        if (sessionId <= 0)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.invalid_session",
                $"会话 ID 非法：{sessionId}。"));
        }

        var session = await _query.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.app.session_not_found",
                $"找不到会话：{sessionId}。",
                Hint: "运行 netlens list 查看已有会话。"));
        }

        long total = 0;
        long attributed = 0;
        long highConfidence = 0;
        long inferredConfidence = 0;
        var accumulators = new Dictionary<string, AppAccumulator>(StringComparer.Ordinal);
        await foreach (var packet in _query.EnumerateSessionAsync(sessionId, ct).ConfigureAwait(false))
        {
            total++;
            if (packet.Ownership is not { } owner || string.IsNullOrWhiteSpace(owner.AppId))
            {
                continue;
            }

            attributed++;
            var isHigh = owner.Confidence is AttributionConfidence.Exact or AttributionConfidence.High;
            var isInferred = owner.Confidence == AttributionConfidence.Inferred;
            if (isHigh)
            {
                highConfidence++;
            }
            else if (isInferred)
            {
                inferredConfidence++;
            }

            if (!accumulators.TryGetValue(owner.AppId, out var accumulator))
            {
                accumulator = new AppAccumulator(owner.AppId);
                accumulators[owner.AppId] = accumulator;
            }

            accumulator.Add(owner, packet, isHigh, isInferred);
        }

        var apps = new List<AppCaptureAppSummary>(accumulators.Count);
        foreach (var accumulator in accumulators.Values)
        {
            apps.Add(accumulator.Build(includeInstances));
        }

        apps.Sort(static (left, right) =>
        {
            var byPackets = right.PacketCount.CompareTo(left.PacketCount);
            if (byPackets != 0)
            {
                return byPackets;
            }

            var byName = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.AppId, right.AppId);
        });

        var warnings = new List<string>();
        if (total == 0)
        {
            warnings.Add("会话内没有包，无法汇总应用归属。");
        }
        else if (attributed == 0)
        {
            warnings.Add("会话内没有归属数据（未按应用抓包或为旧版本未记录归属的会话）。");
        }

        var stats = new AttributionStats(total, attributed, total - attributed, highConfidence, inferredConfidence);
        return new AppCaptureSummary(sessionId, apps, stats, warnings);
    }

    /// <summary>
    /// 归属诊断（只读）：探测组件可用性（Npcap / ETW / 系统连接表 / 应用目录）、读取活动会话过滤计数与流归属表快照，
    /// 并在指定会话已落库时读取其归属汇总作为未归属率；不修改范围、抓包或会话数据。会话 ID 非法抛
    /// <c>capture.app.invalid_session</c>；会话不存在不失败（回退实时计数并写入提示）。
    /// </summary>
    /// <param name="sessionId">会话 ID（可空；<c>null</c> 表示仅做静态环境诊断，不读取会话统计与活动过滤器）。</param>
    /// <param name="topFlows">流归属表快照最多返回条数（0–200；超出被截断）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AppAttributionDiagnostics> GetDiagnosticsAsync(long? sessionId, int topFlows, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (sessionId is <= 0)
        {
            var invalid = sessionId ?? 0;
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.invalid_session",
                $"会话 ID 非法：{invalid.ToString(CultureInfo.InvariantCulture)}。"));
        }

        var limit = Math.Clamp(topFlows, 0, MaxDiagnosticFlows);
        var npcap = _probe.IsNpcapAvailable(out var npcapReason);
        var etw = _probe.IsEtwAvailable(out var etwReason);
        var owners = _probe.IsConnectionTableAvailable(out var ownersReason);
        var catalog = _probe.IsCatalogAvailable(out var catalogReason);
        var hints = new List<string>();
        var sessionFound = false;
        var unknownRate = 0d;
        var isCapturing = false;
        IReadOnlyList<AppScopeFilter> filters = Array.Empty<AppScopeFilter>();

        if (sessionId is { } id)
        {
            filters = _activeFilters?.CurrentFilters(id) ?? Array.Empty<AppScopeFilter>();
            isCapturing = _activeFilters?.IsCapturing(id) ?? false;
            try
            {
                // 会话已落库（进行中或已结束）：归属汇总的未归属占比是权威口径；顺带带出汇总提示（如无归属数据）。
                var summary = await SummarizeAsync(id, includeInstances: false, ct).ConfigureAwait(false);
                sessionFound = true;
                unknownRate = summary.Stats.UnattributedRatio;
                foreach (var warning in summary.Warnings)
                {
                    if (!string.IsNullOrWhiteSpace(warning))
                    {
                        hints.Add(warning);
                    }
                }
            }
            catch (NetLensException ex) when (ex.Error.Kind == ErrorKind.NotFound)
            {
                // 会话不存在（已删除/尚未落库）不使诊断失败：回退实时计数并提示。
                hints.Add($"找不到会话 {id.ToString(CultureInfo.InvariantCulture)}（可能已删除或尚未落库）：未归属率按实时过滤计数处理。");
            }
        }

        long kept = 0, droppedByScope = 0, droppedUnresolved = 0, etwFallback = 0;
        var flowTableSize = 0;
        IReadOnlyList<FlowOwnerSnapshot> topFlowRows = Array.Empty<FlowOwnerSnapshot>();
        var hasFilter = filters.Count > 0;
        if (hasFilter)
        {
            // 多源会话逐源各挂一个过滤器（如网卡 + 环回），计数与流表按源求合并口径。
            var rows = new List<FlowOwnerSnapshot>();
            foreach (var filter in filters)
            {
                kept += filter.KeptCount;
                droppedByScope += filter.DroppedScopeCount;
                droppedUnresolved += filter.UnresolvedCount;
                etwFallback += filter.EtwFallbackCount;
                flowTableSize += filter.FlowOwnerCount;
                rows.AddRange(filter.SnapshotFlowOwners(limit, _clock.UtcNow));
            }

            topFlowRows = [.. rows.OrderByDescending(row => row.UpdatedAt).Take(limit)];
        }

        if (!sessionFound && hasFilter)
        {
            // 未落库/找不到会话时用实时过滤计数估算：未解析 / 全部已判定（保留 + 范围外丢弃 + 未解析）。
            var evaluated = kept + droppedByScope + droppedUnresolved;
            unknownRate = evaluated > 0 ? (double)droppedUnresolved / evaluated : 0d;
        }

        string flowFilterMode;
        if (hasFilter)
        {
            flowFilterMode = etw
                ? "用户态后置过滤（系统连接表 High + ETW 时间窗 Inferred 兜底）"
                : "用户态后置过滤（系统连接表 High；ETW 不可用）";
        }
        else if (isCapturing)
        {
            flowFilterMode = "未启用（当前会话未启用应用范围）";
        }
        else if (sessionId is not null)
        {
            flowFilterMode = sessionFound
                ? "未启用（该会话不是按应用抓包或已结束）"
                : "未启用（会话不存在）";
        }
        else
        {
            flowFilterMode = "未启用（当前没有进行中的按应用抓包）";
        }

        AddHints(
            hints,
            sessionId,
            isCapturing,
            hasFilter,
            droppedByScope,
            droppedUnresolved,
            etwFallback,
            npcap,
            npcapReason,
            etw,
            etwReason,
            owners,
            ownersReason,
            catalog,
            catalogReason,
            unknownRate);
        return new AppAttributionDiagnostics(
            Platform: BuildPlatform(),
            CapturePath: BuildCapturePath(npcap),
            WinDivertAvailable: false,
            WinDivertFlowAvailable: false,
            NpcapAvailable: npcap,
            EtwAvailable: etw,
            FlowFilterMode: flowFilterMode,
            FlowTableSize: flowTableSize,
            UnknownRate: unknownRate,
            DroppedByScope: droppedByScope,
            PendingOverflows: 0,
            Hints: hints,
            DroppedUnresolved: droppedUnresolved,
            EtwFallback: etwFallback,
            KeptPackets: kept,
            IsCapturing: isCapturing,
            SessionId: sessionId,
            ConnectionTableAvailable: owners,
            CatalogAvailable: catalog,
            TopFlows: topFlowRows);
    }

    private static void AddHints(
        List<string> hints,
        long? sessionId,
        bool isCapturing,
        bool hasFilter,
        long droppedByScope,
        long droppedUnresolved,
        long etwFallback,
        bool npcap,
        string? npcapReason,
        bool etw,
        string? etwReason,
        bool owners,
        string? ownersReason,
        bool catalog,
        string? catalogReason,
        double unknownRate)
    {
        if (isCapturing && !hasFilter)
        {
            hints.Add("当前活动会话未启用应用范围（网卡模式）：流归属表与丢弃计数为空；按应用抓包后可查看。");
        }
        else if (sessionId is null)
        {
            hints.Add("当前未指定/没有活动抓包会话：以下为静态环境诊断；开始按应用抓包后可查看实时范围外丢弃、未解析丢弃与流归属表。");
        }

        hints.Add("应用归属实现路径：Npcap 捕获 + 用户态后置过滤（系统连接表 High，ETW 时间窗兜底 Inferred）；WinDivert NETWORK+FLOW 内核归属尚未启用。");
        if (!npcap)
        {
            hints.Add($"未检测到 Npcap：{npcapReason ?? "wpcap.dll 不可用"}。实时抓包不可用；请安装 Npcap（勾选 WinPcap 兼容）后重启，或改用离线文件导入。");
        }

        if (!etw)
        {
            hints.Add($"ETW 归属兜底不可用：{etwReason ?? "原因未知"}。短连接仅依赖系统连接表快照，未归属率可能升高；建议以管理员身份运行。");
        }

        if (!owners)
        {
            hints.Add($"系统连接表不可用：{ownersReason ?? "原因未知"}，无法解析按应用归属。");
        }

        if (!catalog)
        {
            hints.Add($"应用目录不可用：{catalogReason ?? "原因未知"}，无法按应用选择目标。");
        }

        if (hasFilter)
        {
            if (droppedByScope > 0)
            {
                hints.Add(string.Create(CultureInfo.InvariantCulture, $"范围外丢弃 {droppedByScope} 包：归属到非目标应用，按当前范围过滤（属正常现象）。"));
            }

            if (droppedUnresolved > 0)
            {
                hints.Add(string.Create(CultureInfo.InvariantCulture, $"未解析丢弃 {droppedUnresolved} 包：端点无法解析或系统连接表/ETW 均未命中。"));
            }

            if (etwFallback > 0)
            {
                hints.Add(string.Create(CultureInfo.InvariantCulture, $"ETW 推断归属兜底 {etwFallback} 次（置信度 Inferred，低于连接表 High）。"));
            }
        }

        if (unknownRate > UnattributedWarnRatio)
        {
            // 百分比用 InvariantCulture 的整数百分比拼接紧凑的“50%”（P0 在该区域性下会输出带空格的“50 %”）。
            var percent = (unknownRate * 100).ToString("0", CultureInfo.InvariantCulture);
            hints.Add($"未归属率偏高 {percent}%：建议以管理员身份运行，或检查 Npcap/ETW 权限与抓包路径。");
        }
    }

    private static string BuildPlatform()
    {
        var architecture = Environment.Is64BitProcess ? "x64" : "x86";
        var os = OperatingSystem.IsWindows()
            ? $"Windows {Environment.OSVersion.Version}"
            : RuntimeInformation.OSDescription;
        return $"{os.Trim()} · {architecture}";
    }

    private static string BuildCapturePath(bool npcap)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "非 Windows · 仅离线文件导入（实时抓包与应用归属仅支持 Windows）";
        }

        return npcap
            ? "Windows · Npcap 捕获 + 用户态后置过滤（系统连接表 High + ETW 时间窗兜底）"
            : "Windows · 离线文件导入（未检测到 Npcap，实时抓包不可用）";
    }

    private Result<List<AppCaptureTarget>> ResolveAppIds(IReadOnlyList<string> appIds)
    {
        var targets = new List<AppCaptureTarget>(appIds.Count);
        var listing = ListApps(new AppCatalogQuery(IncludeSystem: true));
        if (!listing.Available)
        {
            return Result<List<AppCaptureTarget>>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.catalog_unavailable",
                $"应用选择不可用：{listing.UnavailableReason ?? "当前平台不支持"}",
                Hint: "当前版本应用选择仅支持 Windows；其他系统请使用 --iface 网卡抓包或离线导入。"));
        }

        var byId = new Dictionary<string, AppCandidate>(StringComparer.Ordinal);
        foreach (var candidate in listing.Applications)
        {
            byId[candidate.AppId] = candidate;
        }

        foreach (var raw in appIds)
        {
            var appId = raw?.Trim() ?? string.Empty;
            if (appId.Length == 0)
            {
                return Result<List<AppCaptureTarget>>.Failure(new ErrorInfo(
                    ErrorKind.Validation,
                    "capture.app.invalid_selector",
                    "应用 AppId 不能为空。",
                    Hint: "运行 netlens apps --by-app 查看可抓取应用及其 AppId。"));
            }

            if (!byId.TryGetValue(appId, out var candidate))
            {
                return Result<List<AppCaptureTarget>>.Failure(new ErrorInfo(
                    ErrorKind.NotFound,
                    "capture.app.not_found",
                    $"找不到应用：{appId}（未在运行或 AppId 无效）。",
                    Hint: "运行 netlens apps --by-app 查看可抓取应用及其 AppId。"));
            }

            targets.Add(ToIdentityTarget(candidate));
        }

        return Result<List<AppCaptureTarget>>.Success(targets);
    }

    private static AppCandidate CreateCandidate(string appId, List<RunningProcessInfo> instances)
    {
        var first = instances[0];
        var path = first.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            foreach (var instance in instances)
            {
                if (!string.IsNullOrWhiteSpace(instance.Path))
                {
                    path = instance.Path;
                    break;
                }
            }
        }

        var publisher = (string?)null;
        var hasWindow = false;
        var isElevated = false;
        foreach (var instance in instances)
        {
            if (publisher is null && !string.IsNullOrWhiteSpace(instance.Publisher))
            {
                publisher = instance.Publisher;
            }

            hasWindow |= instance.HasWindow;
            isElevated |= instance.IsElevated;
        }

        return new AppCandidate(
            appId,
            AppIdentityFactory.NormalizeName(first.Name),
            string.IsNullOrWhiteSpace(path) ? null : path,
            instances,
            publisher,
            hasWindow,
            isElevated);
    }

    private static AppCaptureTarget ToIdentityTarget(AppCandidate candidate)
    {
        var normalizedPath = AppIdentityFactory.TryNormalizePath(candidate.Path);
        if (normalizedPath is not null && candidate.AppId.StartsWith("win:path:", StringComparison.Ordinal))
        {
            return new AppCaptureTarget(candidate.AppId, Path: normalizedPath, Label: candidate.Name);
        }

        return new AppCaptureTarget(candidate.AppId, Name: AppIdentityFactory.NormalizeName(candidate.Name), Label: candidate.Name);
    }

    private static bool MatchesSearch(AppCandidate candidate, string search)
    {
        if (candidate.AppId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            candidate.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            (candidate.Path is not null && candidate.Path.Contains(search, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        foreach (var instance in candidate.Instances)
        {
            if (instance.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (instance.Path is not null && instance.Path.Contains(search, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsSystemProcess(RunningProcessInfo process)
    {
        var path = AppIdentityFactory.TryNormalizePath(process.Path);
        if (path is null)
        {
            // 路径不可读的受保护进程按系统进程处理（包含系统应用时可见）。
            return true;
        }

        var windows = _windowsDirectory;
        if (string.IsNullOrEmpty(windows))
        {
            return false;
        }

        return path.Equals(windows, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveWindowsDirectory()
    {
        var directory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Environment.GetEnvironmentVariable("SystemRoot") ?? Environment.GetEnvironmentVariable("windir") ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(directory))
        {
            // 非 Windows 宿主（如 CI 的 Linux 运行器）分析 Windows 进程路径时，按默认安装目录判定系统应用。
            directory = @"C:\Windows";
        }

        return AppIdentityFactory.TryNormalizePath(directory);
    }

    private static void AddTargets(IReadOnlyList<AppCaptureTarget> source, List<AppCaptureTarget> destination, HashSet<string> keys)
    {
        foreach (var target in source)
        {
            if (keys.Add(TargetKey(target)))
            {
                destination.Add(target);
            }
        }
    }

    private static string TargetKey(AppCaptureTarget target) =>
        target.IsPinned
            ? $"pid:{target.Pid}:{target.StartTimeUtcTicks}"
            : !string.IsNullOrEmpty(target.Path) ? $"path:{target.Path}" : $"name:{target.Name}";

    private static ErrorInfo NoTargetError() => new(
        ErrorKind.Validation,
        "capture.app.no_target",
        "至少指定一个应用目标（选择器或 AppId）。",
        Hint: "示例：--app chrome、--app 1；运行 netlens apps --by-app 查看可抓取应用。");

    private sealed class AppAccumulator
    {
        private readonly string _appId;
        private readonly HashSet<int> _pids = [];
        private readonly HashSet<long> _flows = [];
        private readonly Dictionary<int, PidAccumulator> _instances = [];
        private string _name = string.Empty;
        private string? _path;
        private long _packets;
        private long _bytes;
        private long _high;
        private long _inferred;

        public AppAccumulator(string appId) => _appId = appId;

        public void Add(PacketOwnership owner, PacketRecord packet, bool isHigh, bool isInferred)
        {
            if (string.IsNullOrEmpty(_name) && !string.IsNullOrWhiteSpace(owner.ProcessName))
            {
                _name = owner.ProcessName;
            }

            _path ??= string.IsNullOrWhiteSpace(owner.Path) ? null : owner.Path;
            _pids.Add(owner.Pid);
            _packets++;
            _bytes += packet.CapturedLength;
            if (isHigh)
            {
                _high++;
            }
            else if (isInferred)
            {
                _inferred++;
            }

            if (packet.FlowId is { } flowId && flowId > 0)
            {
                _flows.Add(flowId);
            }

            if (!_instances.TryGetValue(owner.Pid, out var instance))
            {
                instance = new PidAccumulator();
                _instances[owner.Pid] = instance;
            }

            instance.Packets++;
            instance.Bytes += packet.CapturedLength;
        }

        public AppCaptureAppSummary Build(bool includeInstances)
        {
            var pids = new List<int>(_pids);
            pids.Sort();
            IReadOnlyList<AppCaptureInstanceSummary> instances;
            if (includeInstances)
            {
                var details = new List<AppCaptureInstanceSummary>(_instances.Count);
                foreach (var pair in _instances)
                {
                    details.Add(new AppCaptureInstanceSummary(pair.Key, pair.Value.Packets, pair.Value.Bytes));
                }

                details.Sort(static (left, right) => left.Pid.CompareTo(right.Pid));
                instances = details;
            }
            else
            {
                instances = Array.Empty<AppCaptureInstanceSummary>();
            }

            return new AppCaptureAppSummary(_appId, _name, _path, pids, _packets, _bytes, _flows.Count, _high, _inferred, instances);
        }
    }

    private sealed class PidAccumulator
    {
        public long Packets { get; set; }

        public long Bytes { get; set; }
    }
}
