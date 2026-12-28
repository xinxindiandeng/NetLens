namespace NetLens.Modules.Remote;

/// <summary>rpcap 远程接口（FINDALLIF_REPLY 条目）。</summary>
/// <param name="Name">接口名（OPEN_REQ 直接使用）。</param>
/// <param name="Description">接口描述。</param>
/// <param name="Flags">接口标志位（PCAP_IF_*）。</param>
public sealed record RpcapInterface(string Name, string Description, uint Flags);

/// <summary>rpcap 抓包统计（STATS_REPLY）。</summary>
/// <param name="Received">内核过滤收到的包数。</param>
/// <param name="InterfaceDropped">网卡丢弃包数。</param>
/// <param name="KernelDropped">内核缓冲丢弃包数。</param>
/// <param name="ServerCaptured">rpcapd 实际发出的包数。</param>
public sealed record RpcapStatistics(uint Received, uint InterfaceDropped, uint KernelDropped, uint ServerCaptured);

/// <summary>rpcap 公共消息头（version 恒为 0，无需保留）。</summary>
/// <param name="Type">消息类型。</param>
/// <param name="Value">附带字段（ERROR 时为错误码）。</param>
/// <param name="Plen">负载长度。</param>
internal readonly record struct RpcapHeader(byte Type, ushort Value, uint Plen);
