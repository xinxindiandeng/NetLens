namespace NetLens.Modules.Capture;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>
/// 连接归属历史缓存：把已解析过的有向四元组（本地地址/端口 → 远端地址/端口）映射到归属结果（PID + 来源 + 置信度），保留短 TTL。
/// 连接表行消失（短连接关闭）或进程退出后，同一流的后续包仍可按缓存归属（主文档 §21.4.3 ClosedTtl 思路）；
/// 缓存同时记录归属来源，保证“ETW 兜底命中 → Inferred”不会被后续缓存命中误标为连接表 High。
/// 热路径由抓包读取循环独占访问；诊断快照可能来自 UI 线程，因此内部以短临界区保护字典（无竞争时开销可忽略）。
/// </summary>
internal sealed class FlowOwnerCache
{
    private const int MaxEntries = 8192;

    private readonly object _gate = new();
    private readonly Dictionary<FlowTupleKey, FlowOwnerEntry> _entries = [];
    private readonly long _ttlMs;

    /// <summary>构造归属历史缓存。</summary>
    /// <param name="ttlMs">条目有效期（毫秒）。</param>
    public FlowOwnerCache(long ttlMs) => _ttlMs = ttlMs;

    /// <summary>当前缓存条目数（含已过期但尚未清理的条目；诊断用）。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>查询包某一端（源端/目的端作为本地端）命中的归属；未命中或已过期返回 <c>null</c>。</summary>
    public OwnerMatch? TryGet(PacketEndpoints endpoints, bool sourceSide, long now)
    {
        var key = KeyOf(endpoints, sourceSide);
        lock (_gate)
        {
            return _entries.TryGetValue(key, out var entry) && now - entry.AtMs < _ttlMs ? entry.Owner : null;
        }
    }

    /// <summary>记录有向四元组的归属结果（超过容量上限时整体清空，避免无界增长）。</summary>
    public void Set(PacketEndpoints endpoints, bool sourceSide, OwnerMatch owner, long now)
    {
        if (!owner.IsResolved)
        {
            return;
        }

        var key = KeyOf(endpoints, sourceSide);
        lock (_gate)
        {
            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }

            _entries[key] = new FlowOwnerEntry(owner, now);
        }
    }

    /// <summary>
    /// 复制当前缓存条目用于诊断快照（不修改缓存、不清理过期项；调用方自行按时间排序与截断）。
    /// 每项保留有向四元组、归属结果与写入时的相对毫秒时间戳（<see cref="Environment.TickCount64"/> 基准）。
    /// </summary>
    public IReadOnlyList<FlowOwnerSnapshotEntry> Snapshot()
    {
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return Array.Empty<FlowOwnerSnapshotEntry>();
            }

            var rows = new List<FlowOwnerSnapshotEntry>(_entries.Count);
            foreach (var pair in _entries)
            {
                var key = pair.Key;
                var value = pair.Value;
                rows.Add(new FlowOwnerSnapshotEntry(
                    key.Transport,
                    key.LocalAddress,
                    key.LocalPort,
                    key.RemoteAddress,
                    key.RemotePort,
                    value.Owner.Pid,
                    value.Owner.Source,
                    value.Owner.Confidence,
                    value.AtMs));
            }

            return rows;
        }
    }

    private static FlowTupleKey KeyOf(PacketEndpoints endpoints, bool sourceSide) =>
        sourceSide
            ? new FlowTupleKey(endpoints.Transport, endpoints.SrcAddress, endpoints.SrcPort, endpoints.DstAddress, endpoints.DstPort)
            : new FlowTupleKey(endpoints.Transport, endpoints.DstAddress, endpoints.DstPort, endpoints.SrcAddress, endpoints.SrcPort);

    private readonly record struct FlowTupleKey(
        ProtocolId Transport,
        IPAddress LocalAddress,
        int LocalPort,
        IPAddress RemoteAddress,
        int RemotePort);

    private readonly record struct FlowOwnerEntry(OwnerMatch Owner, long AtMs);
}

/// <summary>归属缓存条目快照（模块内部类型：供 <see cref="AppScopeFilter"/> 映射为 <see cref="FlowOwnerSnapshot"/>）。</summary>
/// <param name="Transport">传输层协议。</param>
/// <param name="LocalAddress">本地端地址。</param>
/// <param name="LocalPort">本地端端口。</param>
/// <param name="RemoteAddress">远端地址。</param>
/// <param name="RemotePort">远端端口。</param>
/// <param name="Pid">归属进程 PID。</param>
/// <param name="Source">归属来源。</param>
/// <param name="Confidence">归属置信度。</param>
/// <param name="AtMs">写入时的 <see cref="Environment.TickCount64"/> 毫秒值（相对时间）。</param>
internal readonly record struct FlowOwnerSnapshotEntry(
    ProtocolId Transport,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    int Pid,
    AppAttributionSource Source,
    AttributionConfidence Confidence,
    long AtMs);
