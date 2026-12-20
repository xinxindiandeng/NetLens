namespace NetLens.Kernel.Models;

/// <summary>归属来源（主文档 §3.2）。</summary>
public enum AppAttributionSource
{
    WinDivertFlow,
    WinDivertSocket,
    WindowsTcpTable,
    WindowsUdpTable,
    EtwKernelNetwork,
    LinuxProcNet,
    LinuxEbpf,
    MacOsSocketTable,
    ProxyOrigin,
    TunnelOrigin,
    RemoteAgent,
    FileMetadata,
    Unknown,
}
