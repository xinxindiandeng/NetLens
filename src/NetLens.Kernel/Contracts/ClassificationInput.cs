namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>分类输入（单包 + 可选解析结果/流快照/负载样本）。</summary>
public readonly record struct ClassificationInput(
    PacketRecord Packet,
    DissectedPacket? Dissection = null,
    FlowSnapshot? Flow = null,
    ReadOnlyMemory<byte> PayloadSample = default);
