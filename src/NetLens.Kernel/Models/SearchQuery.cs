namespace NetLens.Kernel.Models;

/// <summary>搜索索引查询条件（索引只处理文本模式：子串/整词）。</summary>
public sealed record SearchQuery(
    long SessionId,
    string Text,
    SearchMode Mode = SearchMode.Substring,
    bool CaseSensitive = false,
    int MaxResults = 1000);
