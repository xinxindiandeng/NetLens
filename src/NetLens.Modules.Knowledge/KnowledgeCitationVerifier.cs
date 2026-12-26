namespace NetLens.Modules.Knowledge;

using NetLens.Kernel.Contracts;

/// <summary>
/// 引用核对（§14.4）：逐条校验文章存在、小节存在且片段确为该节正文子串；不通过则剔除并计数。
/// </summary>
public static class KnowledgeCitationVerifier
{
    /// <summary>校验引用列表，返回保留项与剔除数量。</summary>
    public static async ValueTask<(IReadOnlyList<KnowledgeCitation> Kept, int Removed)> VerifyAsync(
        IReadOnlyList<KnowledgeCitation> citations,
        IPackKnowledgeBase knowledge,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(citations);
        ArgumentNullException.ThrowIfNull(knowledge);
        var kept = new List<KnowledgeCitation>();
        var removed = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var citation in citations)
        {
            ct.ThrowIfCancellationRequested();
            var article = await knowledge.GetArticleAsync(citation.ArticleId, ct).ConfigureAwait(false);
            if (article is null || string.IsNullOrWhiteSpace(citation.Snippet))
            {
                removed++;
                continue;
            }

            bool valid;
            if (citation.SectionId is not null)
            {
                var section = article.Sections.FirstOrDefault(s => string.Equals(s.Id, citation.SectionId, StringComparison.Ordinal));
                valid = section is not null && section.Body.Contains(citation.Snippet, StringComparison.Ordinal);
            }
            else
            {
                valid = article.Sections.Any(s => s.Body.Contains(citation.Snippet, StringComparison.Ordinal));
            }

            if (!valid)
            {
                removed++;
                continue;
            }

            if (seen.Add($"{citation.ArticleId}|{citation.SectionId}|{citation.Snippet}"))
            {
                kept.Add(citation);
            }
        }

        return (kept, removed);
    }
}
