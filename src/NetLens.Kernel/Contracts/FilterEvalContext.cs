namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>过滤求值上下文（包记录 + 可选解析结果/流快照/分类结果）。</summary>
public readonly record struct FilterEvalContext(
    PacketRecord Packet,
    DissectedPacket? Dissection = null,
    FlowSnapshot? Flow = null,
    ClassificationResult? Classification = null);
