namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>单层解析结果：本层节点 + 下一层协议与切片范围（端口/流键向下传递）。</summary>
public sealed record DissectionResult(
    ProtocolNode Node,
    ProtocolId NextProtocol = ProtocolId.Unknown,
    int NextOffset = 0,
    int NextLength = 0,
    bool IsComplete = true,
    int? SrcPort = null,
    int? DstPort = null,
    FlowKey? FlowKey = null)
{
    /// <summary>表示当前层后没有可继续解析的协议（但仍保留已解析节点）。</summary>
    public static DissectionResult Terminal(ProtocolNode node) => new(node);
}
