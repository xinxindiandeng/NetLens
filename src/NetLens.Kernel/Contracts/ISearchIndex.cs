namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 搜索索引契约（内存倒排 / SQLite FTS5 双后端）：只负责候选包筛选，最终命中校验与片段生成由搜索服务完成。
/// 未覆盖的会话由搜索服务回退全量扫描并在扫描时补建索引。
/// </summary>
public interface ISearchIndex
{
    /// <summary>写入或替换一条包索引（仅文本模式：子串/整词）。</summary>
    void Index(PacketIndexEntry entry);

    /// <summary>按包 ID 删除索引；不存在返回 <c>false</c>。</summary>
    bool Remove(long packetId);

    /// <summary>查询候选包 ID（按包顺序；查询长度不足以使用索引时返回空序列）。</summary>
    IAsyncEnumerable<long> QueryAsync(SearchQuery query, CancellationToken ct);

    /// <summary>统计匹配的候选包数。</summary>
    Task<int> CountAsync(SearchQuery query, CancellationToken ct);

    /// <summary>该会话是否已被完整索引（默认 <c>false</c>：索引未覆盖时搜索服务回退全量扫描）。</summary>
    bool CoversSession(long sessionId) => false;

    /// <summary>标记会话已被完整索引。</summary>
    void MarkSessionCovered(long sessionId)
    {
    }
}
