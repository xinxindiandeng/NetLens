namespace NetLens.Modules.Capture;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>
/// 连接表归属索引：把 <see cref="ConnectionOwnerEntry"/> 快照组织为“4 元组精确表 + 本地监听/UDP 表 + 通配监听表”，
/// 供每个包以 O(1) 查询归属 PID（热路径不做系统调用）。
/// </summary>
internal sealed class ConnectionOwnerIndex
{
    private readonly Dictionary<TupleKey, int> _exact;
    private readonly Dictionary<LocalKey, int> _local;
    private readonly Dictionary<WildcardKey, int> _wildcard;

    /// <summary>由连接表快照构建索引（跳过无效 PID/端口）。</summary>
    public ConnectionOwnerIndex(IReadOnlyList<ConnectionOwnerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _exact = new Dictionary<TupleKey, int>(entries.Count);
        _local = new Dictionary<LocalKey, int>();
        _wildcard = new Dictionary<WildcardKey, int>();
        foreach (var entry in entries)
        {
            if (entry.Pid <= 0 || entry.LocalPort <= 0)
            {
                continue;
            }

            var hasRemote = entry.RemotePort > 0 && !IsWildcard(entry.RemoteAddress);
            if (hasRemote)
            {
                _exact.TryAdd(new TupleKey(entry.Transport, entry.LocalAddress, entry.LocalPort, entry.RemoteAddress, entry.RemotePort), entry.Pid);
            }
            else if (IsWildcard(entry.LocalAddress))
            {
                _wildcard.TryAdd(new WildcardKey(entry.Transport, entry.LocalPort), entry.Pid);
            }
            else
            {
                _local.TryAdd(new LocalKey(entry.Transport, entry.LocalAddress, entry.LocalPort), entry.Pid);
            }
        }
    }

    /// <summary>
    /// 解析包两端的本地归属：<see cref="OwnerResolution.FromSource"/> 为“包源作为本地端”命中的归属（出站/服务端响应），
    /// <see cref="OwnerResolution.FromDestination"/> 为“包目的作为本地端”命中的归属（入站/请求）。
    /// 非环回包通常只有一端命中；环回包两端都可能命中（调用方按目标范围择一归属）。
    /// </summary>
    public OwnerResolution Resolve(PacketEndpoints endpoints) =>
        new(
            Match(ResolveLocal(endpoints.Transport, endpoints.SrcAddress, endpoints.SrcPort, endpoints.DstAddress, endpoints.DstPort), endpoints.Transport),
            Match(ResolveLocal(endpoints.Transport, endpoints.DstAddress, endpoints.DstPort, endpoints.SrcAddress, endpoints.SrcPort), endpoints.Transport));

    private static OwnerMatch Match(int pid, ProtocolId transport) =>
        pid > 0
            ? new OwnerMatch(
                pid,
                transport == ProtocolId.Tcp ? AppAttributionSource.WindowsTcpTable : AppAttributionSource.WindowsUdpTable,
                AttributionConfidence.High)
            : OwnerMatch.None;

    /// <summary>按“本地地址/端口 + 远端地址/端口”查询本地归属 PID（未命中返回 0）。</summary>
    public int ResolveLocal(ProtocolId transport, IPAddress localAddress, int localPort, IPAddress remoteAddress, int remotePort)
    {
        if (_exact.TryGetValue(new TupleKey(transport, localAddress, localPort, remoteAddress, remotePort), out var pid))
        {
            return pid;
        }

        // 通配本地地址的连接（例如绑定 0.0.0.0:port 的监听/已连接）也按精确 4 元组匹配：本地通配等价于任意本地地址。
        if (!IsWildcard(localAddress) && _exact.TryGetValue(new TupleKey(transport, AnyFor(localAddress), localPort, remoteAddress, remotePort), out pid))
        {
            return pid;
        }

        if (_local.TryGetValue(new LocalKey(transport, localAddress, localPort), out pid))
        {
            return pid;
        }

        if (IsWildcard(localAddress) && _wildcard.TryGetValue(new WildcardKey(transport, localPort), out pid))
        {
            return pid;
        }

        if (_wildcard.TryGetValue(new WildcardKey(transport, localPort), out pid))
        {
            return pid;
        }

        return !IsWildcard(localAddress) && _local.TryGetValue(new LocalKey(transport, AnyFor(localAddress), localPort), out pid) ? pid : 0;
    }

    private static IPAddress AnyFor(IPAddress address) =>
        address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? IPAddress.Any : IPAddress.IPv6Any;

    private static bool IsWildcard(IPAddress? address) =>
        address is not null && (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any));

    private readonly record struct TupleKey(ProtocolId Transport, IPAddress LocalAddress, int LocalPort, IPAddress RemoteAddress, int RemotePort);

    private readonly record struct LocalKey(ProtocolId Transport, IPAddress LocalAddress, int LocalPort);

    private readonly record struct WildcardKey(ProtocolId Transport, int LocalPort);
}

/// <summary>包两端命中的本地进程归属（未命中为 <see cref="OwnerMatch.None"/>；两端相同表示同一进程/来源）。</summary>
internal readonly record struct OwnerResolution(OwnerMatch FromSource, OwnerMatch FromDestination);
