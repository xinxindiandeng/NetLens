namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>解析上下文：当前层帧切片、偏移与上游信息（不可变值类型）。</summary>
public readonly struct DissectionContext
{
    /// <summary>构造解析上下文。</summary>
    public DissectionContext(
        ReadOnlyMemory<byte> frame,
        int offset,
        int length,
        ProtocolNode? parent,
        DissectionOptions options,
        IDissectionServices? services = null,
        int? srcPort = null,
        int? dstPort = null,
        FlowKey? flowKey = null,
        int linkType = 1)
    {
        Frame = frame;
        Offset = offset;
        Length = length;
        Parent = parent;
        Options = options;
        Services = services ?? NullDissectionServices.Instance;
        SrcPort = srcPort;
        DstPort = dstPort;
        FlowKey = flowKey;
        LinkType = linkType;
    }

    /// <summary>整包字节（绝对偏移基准）。</summary>
    public ReadOnlyMemory<byte> Frame { get; }

    /// <summary>当前层起始偏移（包内绝对）。</summary>
    public int Offset { get; }

    /// <summary>当前层长度。</summary>
    public int Length { get; }

    /// <summary>当前层切片。</summary>
    public ReadOnlySpan<byte> Slice => Frame.Span.Slice(Offset, Length);

    /// <summary>绝对偏移（同 <see cref="Offset"/>）。</summary>
    public int AbsoluteOffset => Offset;

    /// <summary>父节点。</summary>
    public ProtocolNode? Parent { get; }

    /// <summary>解析选项。</summary>
    public DissectionOptions Options { get; }

    /// <summary>解析可用服务。</summary>
    public IDissectionServices Services { get; }

    /// <summary>传输层源端口（应用层启发式使用）。</summary>
    public int? SrcPort { get; }

    /// <summary>传输层目的端口。</summary>
    public int? DstPort { get; }

    /// <summary>流键（传输层及以下可读）。</summary>
    public FlowKey? FlowKey { get; }

    /// <summary>链路层类型（DLT，1 = Ethernet）；外部解析兜底据此写临时抓包文件，保持与原始帧一致的封装。</summary>
    public int LinkType { get; }

    /// <summary>为下一层构造子上下文（偏移/长度基于整包绝对坐标）。</summary>
    public DissectionContext ForNext(int nextOffset, int nextLength, ProtocolNode? parent, int? srcPort = null, int? dstPort = null, FlowKey? flowKey = null) =>
        new(Frame, nextOffset, nextLength, parent, Options, Services, srcPort ?? SrcPort, dstPort ?? DstPort, flowKey ?? FlowKey, LinkType);
}
