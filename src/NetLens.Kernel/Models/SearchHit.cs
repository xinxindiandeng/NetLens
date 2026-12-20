namespace NetLens.Kernel.Models;

/// <summary>搜索命中（每包每位置一条；<see cref="Offset"/> 为包内绝对字节偏移，<see cref="Spans"/> 相对于 <see cref="Snippet"/>）。</summary>
public sealed record SearchHit(
    long PacketId,
    long Sequence,
    long? FlowId,
    SearchHitLocation Location,
    int Offset,
    int Length,
    string Snippet,
    IReadOnlyList<MatchSpan> Spans);
