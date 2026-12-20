namespace NetLens.Kernel.Models;

/// <summary>搜索范围（可组合）。</summary>
[Flags]
public enum SearchScope
{
    /// <summary>未指定。</summary>
    None = 0,

    /// <summary>传输层负载（TCP 段负载 / UDP 负载）。</summary>
    Payload = 1,

    /// <summary>整包捕获字节（含各层首部）。</summary>
    PacketBytes = 2,

    /// <summary>负载与整包字节。</summary>
    All = Payload | PacketBytes,
}
