namespace NetLens.Modules.Flows;

/// <summary>TCP 标志位（与首部第 13 字节位定义一致）。</summary>
[Flags]
public enum TcpFlags : byte
{
    /// <summary>无标志。</summary>
    None = 0,

    /// <summary>FIN。</summary>
    Fin = 0x01,

    /// <summary>SYN。</summary>
    Syn = 0x02,

    /// <summary>RST。</summary>
    Rst = 0x04,

    /// <summary>PSH。</summary>
    Psh = 0x08,

    /// <summary>ACK。</summary>
    Ack = 0x10,

    /// <summary>URG。</summary>
    Urg = 0x20,
}
