namespace NetLens.Modules.Capture;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>
/// ETW 归属时间窗表（主文档 §21.4.3「ETW 兜底」）：把内核 TcpIp 事件按“归一化 4 元组 → PID”存入有界表，
/// 只在系统连接表快照未命中时按 5 元组 + 时间窗（默认 500ms）查询，覆盖“两次快照之间建立又关闭”的极端短连接。
/// </summary>
/// <remarks>
/// 设计要点：
/// <list type="bullet">
/// <item>时间窗以“事件进入本表时的本地单调时钟（<see cref="Environment.TickCount64"/>）”为基准，
///   不使用 ETW FILETIME 与包时间戳直接相减，避免跨时钟源（QPC / 系统时间）的换算误差；</item>
/// <item>事件时间戳早于/晚于包判定时刻都可能出现（ETW 异步投递），因此不要求严格先后，只要求判定时刻距入表时刻不超过窗口；
///   包先于事件到达时，后续包仍可在窗口内命中；</item>
/// <item>连接/接受事件可确定为 TCP；send/recv 类事件不区分传输层，以 <see cref="ProtocolId.Unknown"/> 登记为“通配传输层”；</item>
/// <item>有界：超过容量先清过期项，仍满则淘汰最旧一条并计数，绝不无限增长。</item>
/// </list>
/// 线程不安全：由单个抓包读取循环独占使用。
/// </remarks>
internal sealed class EtwOwnerWindow
{
    /// <summary>默认容量（条）。</summary>
    public const int DefaultCapacity = 8192;

    /// <summary>默认时间窗（毫秒）。</summary>
    public const int DefaultWindowMs = 500;

    private readonly Dictionary<OwnerKey, WindowEntry> _entries = [];
    private readonly int _capacity;
    private readonly long _windowMs;
    private long _nextPruneAtMs = long.MinValue;

    /// <summary>构造时间窗表。</summary>
    /// <param name="capacity">最大条目数（至少 1）。</param>
    /// <param name="windowMs">时间窗（毫秒，至少 0；0 表示仅同一判定时刻有效）。</param>
    public EtwOwnerWindow(int capacity = DefaultCapacity, long windowMs = DefaultWindowMs)
    {
        _capacity = Math.Max(1, capacity);
        _windowMs = Math.Max(0, windowMs);
    }

    /// <summary>当前条目数。</summary>
    public int Count => _entries.Count;

    /// <summary>因容量上限被淘汰的条目累计数。</summary>
    public long EvictedCount { get; private set; }

    /// <summary>因字段非法被忽略的事件累计数（PID ≤ 0、端口越界、通配地址等）。</summary>
    public long IgnoredCount { get; private set; }

    /// <summary>
    /// 写入一条 ETW 归属事件；字段非法的事件被忽略并计入 <see cref="IgnoredCount"/>。
    /// </summary>
    /// <param name="evt">事件（本地端/远端、端口、PID）。</param>
    /// <param name="observedAtMs">事件进入本表的本地单调时钟毫秒值（<see cref="Environment.TickCount64"/>）。</param>
    public void Add(NetworkOwnerEvent evt, long observedAtMs)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (!IsValid(evt))
        {
            IgnoredCount++;
            return;
        }

        var key = new OwnerKey(
            NormalizeTransport(evt.Transport),
            Normalize(evt.LocalAddress),
            evt.LocalPort,
            Normalize(evt.RemoteAddress),
            evt.RemotePort);

        // 新键且容量已满：先清理过期项，仍满则淘汰最旧一条（均摊 O(1)，最坏 O(n) 仅在满表且全有效时发生）。
        if (!_entries.ContainsKey(key) && _entries.Count >= _capacity)
        {
            PruneExpired(observedAtMs);
            if (_entries.Count >= _capacity)
            {
                EvictOldest();
            }
        }

        _entries[key] = new WindowEntry(evt.Pid, observedAtMs);
    }

    /// <summary>
    /// 按包两端查询时间窗内的归属 PID：先查“包源端作为本地端”，再查“包目的端作为本地端”（环回/入站包）。
    /// </summary>
    /// <param name="endpoints">包端点。</param>
    /// <param name="sourceSide">为 <c>true</c> 时以包源端为本机端，为 <c>false</c> 时以包目的端为本机端。</param>
    /// <param name="nowMs">当前单调时钟毫秒值。</param>
    /// <param name="pid">命中时输出 PID（未命中为 0）。</param>
    /// <returns>时间窗内命中返回 <c>true</c>。</returns>
    public bool TryResolve(PacketEndpoints endpoints, bool sourceSide, long nowMs, out int pid)
    {
        PruneIfDue(nowMs);
        var local = Normalize(sourceSide ? endpoints.SrcAddress : endpoints.DstAddress);
        var localPort = sourceSide ? endpoints.SrcPort : endpoints.DstPort;
        var remote = Normalize(sourceSide ? endpoints.DstAddress : endpoints.SrcAddress);
        var remotePort = sourceSide ? endpoints.DstPort : endpoints.SrcPort;

        // 先按包的真实传输层查，再按 ETW 通配传输层（Unknown）查；连接/接受事件登记的 TCP 键可被 TCP 包命中。
        if (TryLookup(new OwnerKey(endpoints.Transport, local, localPort, remote, remotePort), nowMs, out pid) ||
            TryLookup(new OwnerKey(ProtocolId.Unknown, local, localPort, remote, remotePort), nowMs, out pid))
        {
            return true;
        }

        pid = 0;
        return false;
    }

    private bool TryLookup(OwnerKey key, long nowMs, out int pid)
    {
        if (_entries.TryGetValue(key, out var entry) && IsFresh(entry, nowMs))
        {
            pid = entry.Pid;
            return true;
        }

        pid = 0;
        return false;
    }

    private bool IsFresh(WindowEntry entry, long nowMs) => nowMs - entry.ObservedAtMs <= _windowMs;

    private void PruneIfDue(long nowMs)
    {
        // 低频清理：窗口为 0 时每次判定都清理，保证过期项不会永久滞留。
        if (nowMs < _nextPruneAtMs)
        {
            return;
        }

        PruneExpired(nowMs);
        _nextPruneAtMs = nowMs + Math.Max(50, _windowMs / 2);
    }

    private void PruneExpired(long nowMs)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        List<OwnerKey>? expired = null;
        foreach (var pair in _entries)
        {
            if (!IsFresh(pair.Value, nowMs))
            {
                (expired ??= []).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _entries.Remove(key);
        }
    }

    private void EvictOldest()
    {
        var hasOldest = false;
        var oldestKey = default(OwnerKey);
        var oldestAt = long.MaxValue;
        foreach (var pair in _entries)
        {
            if (pair.Value.ObservedAtMs < oldestAt)
            {
                oldestAt = pair.Value.ObservedAtMs;
                oldestKey = pair.Key;
                hasOldest = true;
            }
        }

        if (hasOldest && _entries.Remove(oldestKey))
        {
            EvictedCount++;
        }
    }

    private static bool IsValid(NetworkOwnerEvent evt)
    {
        if (evt.Pid <= 0 || evt.LocalPort <= 0 || evt.RemotePort <= 0 || evt.LocalPort > 65535 || evt.RemotePort > 65535)
        {
            return false;
        }

        if (evt.Transport is not (ProtocolId.Tcp or ProtocolId.Udp or ProtocolId.Unknown))
        {
            return false;
        }

        return IsConcrete(evt.LocalAddress) && IsConcrete(evt.RemoteAddress);
    }

    private static bool IsConcrete(IPAddress? address) =>
        address is not null &&
        !address.Equals(IPAddress.Any) &&
        !address.Equals(IPAddress.IPv6Any) &&
        !address.Equals(IPAddress.Broadcast);

    private static ProtocolId NormalizeTransport(ProtocolId transport) => transport;

    /// <summary>IPv4-mapped IPv6（<c>::ffff:a.b.c.d</c>）归一为 IPv4，避免与 IPv4 帧端点查表不匹配。</summary>
    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private readonly record struct OwnerKey(
        ProtocolId Transport,
        IPAddress LocalAddress,
        int LocalPort,
        IPAddress RemoteAddress,
        int RemotePort);

    private readonly record struct WindowEntry(int Pid, long ObservedAtMs);
}
