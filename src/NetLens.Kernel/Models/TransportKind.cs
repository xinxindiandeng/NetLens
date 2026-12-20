namespace NetLens.Kernel.Models;

/// <summary>应用层会话承载的传输类型。</summary>
public enum TransportKind
{
    /// <summary>TCP。</summary>
    Tcp,

    /// <summary>QUIC（HTTP/3）。</summary>
    Quic,
}
