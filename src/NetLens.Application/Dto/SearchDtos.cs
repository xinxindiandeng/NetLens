namespace NetLens.Application.Dto;

/// <summary>命中片段内的匹配区间（相对片段起始字节偏移）。</summary>
public sealed record MatchSpanDto(int Offset, int Length);

/// <summary>搜索命中 DTO。</summary>
public sealed record SearchHitDto(
    long PacketId,
    long Sequence,
    long? FlowId,
    string Location,
    int Offset,
    int Length,
    string Snippet,
    IReadOnlyList<MatchSpanDto> Spans);

/// <summary>搜索结果 DTO（Truncated 为真表示命中数超过上限被截断）。</summary>
public sealed record SearchResultDto(IReadOnlyList<SearchHitDto> Hits, int Count, bool Truncated);
