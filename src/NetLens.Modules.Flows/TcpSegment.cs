namespace NetLens.Modules.Flows;

/// <summary>TCP 段视图（供流重组消费；负载为只读视图，重组器内部会复制）。</summary>
public readonly record struct TcpSegment(
    uint Sequence,
    uint Acknowledgment,
    TcpFlags Flags,
    int Window,
    ReadOnlyMemory<byte> Payload,
    DateTimeOffset Timestamp)
{
    /// <summary>是否携带 SYN。</summary>
    public bool IsSyn => (Flags & TcpFlags.Syn) != 0;

    /// <summary>是否携带 FIN。</summary>
    public bool IsFin => (Flags & TcpFlags.Fin) != 0;

    /// <summary>是否携带 RST。</summary>
    public bool IsRst => (Flags & TcpFlags.Rst) != 0;

    /// <summary>是否携带 ACK。</summary>
    public bool IsAck => (Flags & TcpFlags.Ack) != 0;
}
