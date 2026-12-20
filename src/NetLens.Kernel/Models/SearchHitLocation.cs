namespace NetLens.Kernel.Models;

/// <summary>命中位置类型。</summary>
public enum SearchHitLocation
{
    /// <summary>传输层负载。</summary>
    Payload,

    /// <summary>整包字节。</summary>
    PacketBytes,

    /// <summary>协议字段。</summary>
    Field,
}
