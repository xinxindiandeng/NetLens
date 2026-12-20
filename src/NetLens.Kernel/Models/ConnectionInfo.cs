namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>应用层会话的连接信息。</summary>
public sealed record ConnectionInfo(
    Endpoint Client,
    Endpoint Server,
    TransportKind Transport = TransportKind.Tcp,
    Endpoint? UpstreamProxy = null,
    bool ViaMitm = false);
