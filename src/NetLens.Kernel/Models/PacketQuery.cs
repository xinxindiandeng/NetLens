namespace NetLens.Kernel.Models;

/// <summary>包查询条件（游标分页：按 Sequence 升序，AfterSequence 为上一页最后序号）。</summary>
public sealed record PacketQuery(
    long SessionId,
    long? AfterSequence = null,
    int Limit = 200,
    ProtocolId? AppProtocol = null,
    PacketDirection? Direction = null,
    long? FlowId = null)
{
    /// <summary>单页上限，防止全量扫描/序列化（编程规范 §17）。</summary>
    public const int MaxLimit = 2000;

    /// <summary>校正后的页大小。</summary>
    public int EffectiveLimit => Math.Clamp(Limit, 1, MaxLimit);
}
