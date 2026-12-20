namespace NetLens.Modules.Capture;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>
/// 连接归属历史缓存：把已解析过的有向四元组（本地地址/端口 → 远端地址/端口）映射到归属结果（PID + 来源 + 置信度），保留短 TTL。
/// 连接表行消失（短连接关闭）或进程退出后，同一流的后续包仍可按缓存归属（主文档 §21.4.3 ClosedTtl 思路）；
/// 缓存同时记录归属来源，保证“ETW 兜底命中 → Inferred”不会被后续缓存命中误标为连接表 High。
/// 线程不安全：由抓包读取循环独占使用。
/// </summary>
internal sealed class FlowOwnerCache
{
    private const int MaxEntries = 8192;

    private readonly Dictionary<FlowTupleKey, FlowOwnerEntry> _entries = [];
    private readonly long _ttlMs;

    /// <summary>构造归属历史缓存。</summary>
    /// <param name="ttlMs">条目有效期（毫秒）。</param>
    public FlowOwnerCache(long ttlMs) => _ttlMs = ttlMs;

    /// <summary>查询包某一端（源端/目的端作为本地端）命中的归属；未命中或已过期返回 <c>null</c>。</summary>
    public OwnerMatch? TryGet(PacketEndpoints endpoints, bool sourceSide, long now)
    {
        var key = KeyOf(endpoints, sourceSide);
        return _entries.TryGetValue(key, out var entry) && now - entry.AtMs < _ttlMs ? entry.Owner : null;
    }

    /// <summary>记录有向四元组的归属结果（超过容量上限时整体清空，避免无界增长）。</summary>
    public void Set(PacketEndpoints endpoints, bool sourceSide, OwnerMatch owner, long now)
    {
        if (!owner.IsResolved)
        {
            return;
        }

        if (_entries.Count >= MaxEntries)
        {
            _entries.Clear();
        }

        _entries[KeyOf(endpoints, sourceSide)] = new FlowOwnerEntry(owner, now);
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
