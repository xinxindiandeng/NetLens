namespace NetLens.Modules.Capture;

using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>应用范围过滤结论。</summary>
public enum AppFilterDecision
{
    /// <summary>属于目标应用/子进程，保留并附带归属。</summary>
    Keep,

    /// <summary>解析出归属进程但不在目标范围内，丢弃（计入范围外丢弃）。</summary>
    DropScope,

    /// <summary>无法解析端点或未命中系统连接表/ETW 兜底，丢弃（计入未解析）。</summary>
    DropUnresolved,
}

/// <summary>
/// 应用定向抓包过滤器（Npcap 回退路径的用户态后置过滤，主文档 §21.3/§21.4）：
/// 周期性刷新“目标 PID 集合”（支持按名称/路径匹配未来新实例、子进程树展开、固定实例启动时间校验）与“连接表归属索引”（200ms 缓存），
/// 每个包只做端点解析 + O(1) 查表 + 归属历史缓存命中，不在热路径做完整进程枚举。
/// 已解析的连接归属与进程快照保留短 TTL，短连接关闭或进程退出后同一流的后续包仍可归属（尾部包不丢）。
/// 极端短连接（连接表快照来不及看到）由可选的 ETW 归属时间窗兜底：未命中连接表时查询最近 500ms 内的
/// TcpIp connect/accept/send/recv 事件（来源 <see cref="AppAttributionSource.EtwKernelNetwork"/>，置信度 Inferred）。
/// 线程不安全：由单个抓包读取循环独占使用。
/// </summary>
public sealed class AppScopeFilter
{
    private static readonly TimeSpan DefaultProcessRefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DefaultOwnerRefreshInterval = TimeSpan.FromMilliseconds(200);
    private const long RetryIntervalMs = 500;
    private const long FlowOwnerTtlMs = 30_000;

    private readonly IConnectionOwnerProvider _owners;
    private readonly long _ownerIntervalMs;
    private readonly AppProcessResolver _processes;
    private readonly RetryGate<PacketEndpoints> _ownerRetries = new(RetryIntervalMs);
    private readonly FlowOwnerCache _flowOwners = new(FlowOwnerTtlMs);
    private readonly IEtwNetworkOwnerSource? _etw;
    private readonly EtwOwnerWindow _etwWindow = new(EtwOwnerWindow.DefaultCapacity, EtwOwnerWindow.DefaultWindowMs);

    private ConnectionOwnerIndex _index = new(Array.Empty<ConnectionOwnerEntry>());
    private long _nextOwnerRefreshAt = long.MinValue;
    private long _keptCount;
    private long _droppedScopeCount;
    private long _unresolvedCount;
    private long _etwFallbackCount;

    /// <summary>构造应用范围过滤器。</summary>
    /// <param name="scope">不可变的应用目标范围。</param>
    /// <param name="catalog">运行中进程目录（刷新目标 PID 集合与按需描述进程）。</param>
    /// <param name="owners">系统连接表读取器（归属索引）。</param>
    /// <param name="processRefreshInterval">进程目标刷新间隔；<c>null</c> 用默认 1 秒，<see cref="TimeSpan.Zero"/> 表示每次判定都刷新（测试用）。</param>
    /// <param name="ownerRefreshInterval">连接表刷新间隔；<c>null</c> 用默认 200ms，<see cref="TimeSpan.Zero"/> 表示每次判定都刷新（测试用）。</param>
    /// <param name="etwOwners">可选的 ETW 归属事件源（连接表快照未命中时的短连接兜底；<c>null</c> 表示未启用）。</param>
    public AppScopeFilter(
        AppCaptureScope scope,
        IApplicationCatalog catalog,
        IConnectionOwnerProvider owners,
        TimeSpan? processRefreshInterval = null,
        TimeSpan? ownerRefreshInterval = null,
        IEtwNetworkOwnerSource? etwOwners = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(owners);
        _owners = owners;
        _etw = etwOwners;
        _processes = new AppProcessResolver(scope, catalog, ToMilliseconds(processRefreshInterval ?? DefaultProcessRefreshInterval));
        _ownerIntervalMs = ToMilliseconds(ownerRefreshInterval ?? DefaultOwnerRefreshInterval);
    }

    /// <summary>保留的目标包计数（抓包线程写、诊断线程读，按原子读写访问）。</summary>
    public long KeptCount => Interlocked.Read(ref _keptCount);

    /// <summary>归属命中但不在目标范围而丢弃的包计数（DroppedByScope）。</summary>
    public long DroppedScopeCount => Interlocked.Read(ref _droppedScopeCount);

    /// <summary>端点/归属无法解析而丢弃的包计数。</summary>
    public long UnresolvedCount => Interlocked.Read(ref _unresolvedCount);

    /// <summary>通过 ETW 时间窗兜底解析出归属的端次数（诊断用：归属来源为 <see cref="AppAttributionSource.EtwKernelNetwork"/>）。</summary>
    public long EtwFallbackCount => Interlocked.Read(ref _etwFallbackCount);

    /// <summary>当前连接归属历史缓存条目数（诊断用：流归属表大小）。</summary>
    public int FlowOwnerCount => _flowOwners.Count;

    /// <summary>当前生效的目标 PID 集合（最近一次刷新结果；诊断/测试用）。</summary>
    public IReadOnlyCollection<int> TargetPids => _processes.TargetPids;

    /// <summary>当前生效的应用抓包范围（热更新后为新范围；诊断/测试用）。</summary>
    public AppCaptureScope Scope => _processes.Scope;

    /// <summary>
    /// 热替换应用抓包范围：仅标记解析器刷新（下一次判定重建目标 PID 集合），不中断读取循环、
    /// 不清空归属历史缓存（已归属流保留 TTL 以覆盖尾部包）；已有包与序号不变。
    /// </summary>
    /// <param name="scope">新的不可变应用抓包范围。</param>
    public void UpdateScope(AppCaptureScope scope) => _processes.UpdateScope(scope);

    /// <summary>
    /// 读取当前连接归属历史缓存快照（诊断/UI；不含包载荷）：按最近写入时间降序取前 <paramref name="limit"/> 条，
    /// 并按 <paramref name="nowUtc"/> 换算为绝对更新时间（缓存内部以相对毫秒保存写入时刻）。
    /// 可在抓包进行中从诊断线程调用（缓存内部有锁保护；快照不含未完成状态）。
    /// </summary>
    /// <param name="limit">最多返回条数（≤0 返回空）。</param>
    /// <param name="nowUtc">当前 UTC 时间（换算条目更新时间）。</param>
    public IReadOnlyList<FlowOwnerSnapshot> SnapshotFlowOwners(int limit, DateTimeOffset nowUtc)
    {
        if (limit <= 0)
        {
            return Array.Empty<FlowOwnerSnapshot>();
        }

        var entries = _flowOwners.Snapshot();
        if (entries.Count == 0)
        {
            return Array.Empty<FlowOwnerSnapshot>();
        }

        var ordered = new List<FlowOwnerSnapshotEntry>(entries);
        ordered.Sort(static (left, right) => right.AtMs.CompareTo(left.AtMs));
        var nowMs = Environment.TickCount64;
        var count = Math.Min(limit, ordered.Count);
        var rows = new List<FlowOwnerSnapshot>(count);
        for (var i = 0; i < count; i++)
        {
            var entry = ordered[i];
            var age = Math.Max(0, nowMs - entry.AtMs);
            rows.Add(new FlowOwnerSnapshot(
                new FlowKey(entry.Transport, entry.LocalAddress, entry.LocalPort, entry.RemoteAddress, entry.RemotePort),
                entry.Pid,
                $"pid:{entry.Pid.ToString(CultureInfo.InvariantCulture)}",
                entry.Source,
                entry.Confidence,
                nowUtc.AddMilliseconds(-age)));
        }

        return rows;
    }

    /// <summary>判定单个原始包是否属于目标应用；命中时输出进程归属。</summary>
    public AppFilterDecision Evaluate(RawPacket raw, out PacketOwnership? ownership)
    {
        ownership = null;
        var now = Environment.TickCount64;
        if (!PacketEndpointReader.TryRead(raw.Data.Span, raw.LinkType, out var endpoints))
        {
            _processes.RefreshIfDue(now);
            Interlocked.Increment(ref _unresolvedCount);
            return AppFilterDecision.DropUnresolved;
        }

        // 先解析归属（历史缓存 → 索引 → ETW 时间窗 → 未命中强制刷新一次）并立即判定目标归属，再做周期刷新：
        // 缩短首包判定延迟，避免刷新耗时把短连接窗口拖过；已归属的流由历史缓存兜底后续包。
        var owners = ResolveOwners(endpoints, now);
        var resolved = owners.FromSource.IsResolved || owners.FromDestination.IsResolved;
        var selected = OwnerMatch.None;
        RunningProcessInfo? process = null;
        var matched = resolved && TrySelectTarget(owners, now, out selected, out process);
        _processes.RefreshIfDue(now);
        RefreshOwnersIfDue(now);
        if (!resolved)
        {
            Interlocked.Increment(ref _unresolvedCount);
            return AppFilterDecision.DropUnresolved;
        }

        if (!matched)
        {
            Interlocked.Increment(ref _droppedScopeCount);
            return AppFilterDecision.DropScope;
        }

        ownership = CreateOwnership(selected, process!);
        Interlocked.Increment(ref _keptCount);
        return AppFilterDecision.Keep;
    }

    /// <summary>
    /// 查归属：先查归属历史缓存（流已归属过则零系统调用），再查当前连接表索引，最后查 ETW 时间窗（短连接兜底）；
    /// 任一端缺失时强制刷新连接表一次并重试（缓存窗口内新建立的短连接不会出现在旧快照里；
    /// 环回场景下服务端监听进程可能已解析、客户端连接行却缺失），同一端点 500ms 内最多重试一次，
    /// 避免未归属流量（ARP/组播等）每包触发系统调用。
    /// </summary>
    private OwnerResolution ResolveOwners(PacketEndpoints endpoints, long now)
    {
        PullEtw(now);
        var owners = ResolveBoth(endpoints, now, out var etwSource, out var etwDestination);
        var missingSide = !owners.FromSource.IsResolved || !owners.FromDestination.IsResolved;
        if (missingSide && _ownerRetries.TryEnter(endpoints))
        {
            var firstEtwSource = etwSource;
            var firstEtwDestination = etwDestination;
            RefreshOwners(force: true);
            PullEtw(now);
            owners = ResolveBoth(endpoints, now, out etwSource, out etwDestination);

            // 重试前首次解析已由 ETW 时间窗命中并写入归属历史缓存：第二遍会直接命中缓存而不再置 fresh 标记。
            // 仅当重试后的最终归属仍为 ETW 推断时才承接首次命中（被连接表 High 纠正的尝试不计入兜底次数）。
            etwSource = etwSource || (firstEtwSource && owners.FromSource.Source == AppAttributionSource.EtwKernelNetwork);
            etwDestination = etwDestination || (firstEtwDestination && owners.FromDestination.Source == AppAttributionSource.EtwKernelNetwork);
        }

        // 只统计最终被采纳的 ETW 推断归属：刷新连接表后被 High 归属纠正的尝试不计入兜底次数。
        if (etwSource)
        {
            Interlocked.Increment(ref _etwFallbackCount);
        }

        if (etwDestination)
        {
            Interlocked.Increment(ref _etwFallbackCount);
        }

        return owners;
    }

    private OwnerResolution ResolveBoth(PacketEndpoints endpoints, long now, out bool etwSource, out bool etwDestination)
    {
        var fromSource = ResolveSide(endpoints, sourceSide: true, now, out etwSource);
        var fromDestination = ResolveSide(endpoints, sourceSide: false, now, out etwDestination);
        return new OwnerResolution(fromSource, fromDestination);
    }

    private OwnerMatch ResolveSide(PacketEndpoints endpoints, bool sourceSide, long now, out bool freshEtw)
    {
        freshEtw = false;
        // 先查当前连接表索引：实时连接表行置信度最高（High），且可纠正此前 ETW 兜底写入的推断归属；
        // 连接表行消失（短连接关闭/进程退出）后再由历史缓存保留已归属结果，缓存也未命中才查 ETW 时间窗。
        var pid = sourceSide
            ? _index.ResolveLocal(endpoints.Transport, endpoints.SrcAddress, endpoints.SrcPort, endpoints.DstAddress, endpoints.DstPort)
            : _index.ResolveLocal(endpoints.Transport, endpoints.DstAddress, endpoints.DstPort, endpoints.SrcAddress, endpoints.SrcPort);
        if (pid > 0)
        {
            var tableHit = new OwnerMatch(pid, TableSource(endpoints.Transport), AttributionConfidence.High);
            _flowOwners.Set(endpoints, sourceSide, tableHit, now);
            return tableHit;
        }

        var cached = _flowOwners.TryGet(endpoints, sourceSide, now);
        if (cached is { } hit)
        {
            return hit;
        }

        // 连接表快照未命中：尝试 ETW 时间窗（仅覆盖最近 500ms 内核事件）；命中后写入历史缓存避免后续包反复查窗。
        if (_etw is not null && _etwWindow.TryResolve(endpoints, sourceSide, now, out var etwPid))
        {
            var etwHit = new OwnerMatch(etwPid, AppAttributionSource.EtwKernelNetwork, AttributionConfidence.Inferred);
            _flowOwners.Set(endpoints, sourceSide, etwHit, now);
            freshEtw = true;
            return etwHit;
        }

        return OwnerMatch.None;
    }

    /// <summary>
    /// 在包两端归属中择一：优先“属于目标范围的那一端”（环回包两端都是本机进程时，客户端或服务端任一在范围内都保留，
    /// 归属记为目标进程）；两端都不在范围内则返回源端（或目的端）归属供范围外丢弃计数使用。
    /// </summary>
    private bool TrySelectTarget(OwnerResolution owners, long now, out OwnerMatch matched, out RunningProcessInfo? process)
    {
        if (owners.FromSource.IsResolved && _processes.TryResolveTarget(owners.FromSource.Pid, now, out process))
        {
            matched = owners.FromSource;
            return true;
        }

        if (owners.FromDestination.IsResolved && _processes.TryResolveTarget(owners.FromDestination.Pid, now, out process))
        {
            matched = owners.FromDestination;
            return true;
        }

        matched = owners.FromSource.IsResolved ? owners.FromSource : owners.FromDestination;
        process = null;
        return false;
    }

    private static PacketOwnership CreateOwnership(OwnerMatch match, RunningProcessInfo process) =>
        new(
            AppIdentityFactory.Create(process.Name, process.Path),
            process.Name,
            match.Pid,
            process.Path,
            match.Source,
            match.Confidence);

    private static AppAttributionSource TableSource(ProtocolId transport) =>
        transport == ProtocolId.Tcp ? AppAttributionSource.WindowsTcpTable : AppAttributionSource.WindowsUdpTable;

    /// <summary>拉取 ETW 事件源队列并写入时间窗表（源未启用/无事件时零开销；实现异常不进入抓包主链路）。</summary>
    private void PullEtw(long now)
    {
        if (_etw is null)
        {
            return;
        }

        try
        {
            var events = _etw.DrainEvents();
            for (var i = 0; i < events.Count; i++)
            {
                _etwWindow.Add(events[i], now);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // ETW 源拉取异常：本次仅跳过兜底，不中断过滤与抓包。
        }
    }

    private void RefreshOwnersIfDue(long now)
    {
        if (now >= _nextOwnerRefreshAt)
        {
            RefreshOwners();
            _nextOwnerRefreshAt = now + _ownerIntervalMs;
        }
    }

    private void RefreshOwners(bool force = false)
    {
        try
        {
            _index = new ConnectionOwnerIndex(_owners.Snapshot(force));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 连接表读取失败：保留上一次索引（可能为空），未命中包按未解析丢弃并计数。
        }
    }

    private static long ToMilliseconds(TimeSpan interval) =>
        interval <= TimeSpan.Zero ? 0 : (long)Math.Min(interval.TotalMilliseconds, int.MaxValue);
}
