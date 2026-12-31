namespace NetLens.Kernel.Models;

/// <summary>协议分区类型（UI 规范 §24.2（4）），只由已解析层的字段偏移得出，不重复解析。</summary>
public enum ByteRegionKind
{
    /// <summary>链路层头（以太网头；WinDivert IP 层抓包时没有）。</summary>
    Link,

    /// <summary>网络层头（IPv4 / IPv6）。</summary>
    Network,

    /// <summary>传输层头（TCP 含选项 / UDP 8 字节）。</summary>
    Transport,

    /// <summary>应用层数据（传输头之后的剩余字节）。</summary>
    App,

    /// <summary>填充 / 不解析尾部（网络层声明的报文长度之后的字节，如以太网最小帧补齐）。</summary>
    Padding,

    /// <summary>重组流来源中本包载荷贡献的字节区间（<c>ReassembledStream</c> 专用，标出该包在流内的位置）。</summary>
    PacketContribution,
}

/// <summary>字节视图内的协议分区：<see cref="Offset"/> 相对当前来源窗口起点（如传输载荷来源的 0 = 传输头之后）。</summary>
public sealed record ByteRegion(ByteRegionKind Kind, int Offset, int Length);
