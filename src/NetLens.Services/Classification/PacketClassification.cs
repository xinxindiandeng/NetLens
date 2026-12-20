namespace NetLens.Services.Classification;

using NetLens.Kernel.Models;

/// <summary>单包分类结果聚合（分类结果 + 着色 + 风险专家信息）。</summary>
public sealed record PacketClassification(
    PacketRecord Record,
    DissectedPacket? Dissection,
    ClassificationResult Result,
    PacketColor? Color,
    IReadOnlyList<ExpertInfo> Experts);
