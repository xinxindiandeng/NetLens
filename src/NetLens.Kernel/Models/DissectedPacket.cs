namespace NetLens.Kernel.Models;

/// <summary>单包解析结果（不可变）。</summary>
public sealed record DissectedPacket(
    long PacketId,
    ProtocolId TopProtocol,
    ProtocolNode Root,
    IReadOnlyDictionary<string, ProtocolNode> Layers,
    int PayloadOffset,
    int PayloadLength,
    DissectionOutcome Outcome,
    FlowKey? FlowKey = null)
{
    /// <summary>按显示过滤器前缀取层节点。</summary>
    public ProtocolNode? Layer(string filterName) =>
        Layers.TryGetValue(filterName, out var node) ? node : null;

    /// <summary>深度优先遍历协议树。</summary>
    public IEnumerable<ProtocolNode> Walk() => Root.Walk();
}
