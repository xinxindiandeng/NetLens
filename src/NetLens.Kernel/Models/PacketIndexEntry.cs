namespace NetLens.Kernel.Models;

/// <summary>写入搜索索引的单包条目（包 ID 为存储层分配的全局唯一 ID）。</summary>
public sealed record PacketIndexEntry(
    long SessionId,
    long PacketId,
    long? FlowId,
    string Protocol,
    string Text);
