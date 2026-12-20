namespace NetLens.Kernel.Models;

/// <summary>抓包源类型（主文档 §3.2）。</summary>
public enum CaptureSourceKind
{
    Pcap,
    RawSocket,
    Driver,
    NfQueue,
    Ebpf,
    Proxy,
    Tun,
    TunGateway,
    MobileVpnTunnel,
    TShark,
    File,
    RemoteAgent,
    SshTShark,
    Rpcap,
    PacketCraft,
}
