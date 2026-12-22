namespace NetLens.Kernel.Scheduling;

/// <summary>内存租约用途（主文档 §3.6.1；内存归属只在 <c>IMemoryGovernor</c> 记账）。</summary>
public enum MemoryLeaseKind
{
    /// <summary>实时抓包环形缓冲。</summary>
    RingBuffer,

    /// <summary>包批处理缓冲。</summary>
    PacketBatch,

    /// <summary>TCP 重组缓冲。</summary>
    Reassembly,

    /// <summary>搜索索引。</summary>
    SearchIndex,

    /// <summary>通用缓存。</summary>
    Cache,

    /// <summary>AI 上下文。</summary>
    AiContext,

    /// <summary>知识库缓存。</summary>
    KnowledgeCache,

    /// <summary>插件专属账户。</summary>
    Plugin,

    /// <summary>解码缓冲。</summary>
    DecodeBuffer,

    /// <summary>保留载荷（解密/导出临时缓冲）。</summary>
    RetainedPayload,
}
