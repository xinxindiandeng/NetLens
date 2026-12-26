namespace NetLens.Modules.Knowledge;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 内置离线知识库（§14.4）：内嵌协议 / 字段 / 常见包 / 故障文章与学习路径，合并插件知识包（<see cref="IKnowledgeProvider"/>）；
/// 检索按关键词（标题 3 / 标签 2 / 小节 1）+ 协议 + 类别打分排序，无命中返回空列表。
/// </summary>
public sealed class BuiltInKnowledgeBase : IPackKnowledgeBase
{
    private readonly object _sync = new();
    private readonly IReadOnlyList<KnowledgeArticle> _builtinArticles;
    private readonly IReadOnlyList<LearningPath> _builtinPaths;
    private readonly Dictionary<string, ProviderBundle> _providers = new(StringComparer.Ordinal);

    /// <summary>使用内嵌离线数据创建知识库。</summary>
    public BuiltInKnowledgeBase()
    {
        var data = KnowledgeData.Shared;
        _builtinArticles = [.. data.Articles];
        _builtinPaths = [.. data.Paths];
        BuiltInTraits = [.. data.Traits];
    }

    /// <summary>内置包特性条目（特性匹配规则见 <see cref="PacketTraitCatalog"/>）。</summary>
    public IReadOnlyList<PacketTrait> BuiltInTraits { get; }

    /// <inheritdoc />
    public int ArticleCount
    {
        get
        {
            lock (_sync)
            {
                return _builtinArticles.Count + _providers.Values.Sum(p => p.Articles.Count);
            }
        }
    }

    /// <summary>插件知识包提供的包特性快照。</summary>
    public IReadOnlyList<PacketTrait> ProviderTraits()
    {
        lock (_sync)
        {
            return [.. _providers.Values.SelectMany(p => p.Traits)];
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<KnowledgeArticle>> SearchAsync(KnowledgeQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        var max = Math.Clamp(query.MaxResults, 1, 50);
        var tokens = KnowledgeTextTokenizer.Tokenize(query.Text);
        var scored = new List<(KnowledgeArticle Article, double Score)>();
        foreach (var article in SnapshotArticles())
        {
            if (query.Protocol is { } protocol && !MatchesProtocol(article, protocol))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(query.Category)
                && !string.Equals(article.Category, query.Category, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (query.Tags is { Count: > 0 } tags
                && !tags.Any(tag => article.Tags.Any(at => string.Equals(at, tag, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }

            double score = 0;
            if (tokens.Count > 0)
            {
                foreach (var token in tokens)
                {
                    score += ScoreToken(article, token);
                }

                if (score <= 0)
                {
                    continue;
                }
            }

            if (query.Protocol is not null)
            {
                score += 2;
            }

            if (article.Category is "troubleshooting" or "field")
            {
                score += 0.5;
            }

            scored.Add((article, score));
        }

        var result = scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Article.Id, StringComparer.Ordinal)
            .Take(max)
            .Select(item => query.IncludeSections ? item.Article : item.Article with { Sections = [] })
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<KnowledgeArticle>>(result);
    }

    /// <inheritdoc />
    public ValueTask<KnowledgeArticle?> GetArticleAsync(string articleId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(articleId))
        {
            return ValueTask.FromResult<KnowledgeArticle?>(null);
        }

        var match = SnapshotArticles().FirstOrDefault(a => string.Equals(a.Id, articleId, StringComparison.Ordinal));
        return ValueTask.FromResult(match);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<LearningPath>> GetLearningPathsAsync(string? protocol, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var all = SnapshotPaths();
        if (string.IsNullOrWhiteSpace(protocol))
        {
            return ValueTask.FromResult<IReadOnlyList<LearningPath>>(all);
        }

        var normalized = protocol.Trim();
        var result = all
            .Where(path => path.Protocol is not null
                && (string.Equals(path.Protocol, normalized, StringComparison.OrdinalIgnoreCase)
                    || (Enum.TryParse<ProtocolId>(normalized, ignoreCase: true, out var parsed)
                        && string.Equals(path.Protocol, parsed.ToString(), StringComparison.OrdinalIgnoreCase))))
            .ToList();
        return ValueTask.FromResult<IReadOnlyList<LearningPath>>(result);
    }

    /// <inheritdoc />
    public async ValueTask RegisterProviderAsync(IKnowledgeProvider provider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (string.IsNullOrWhiteSpace(provider.Id))
        {
            throw new ArgumentException("知识包提供者 Id 不能为空。", nameof(provider));
        }

        var articles = await provider.GetArticlesAsync(ct).ConfigureAwait(false);
        var traits = await provider.GetTraitsAsync(ct).ConfigureAwait(false);
        var paths = await provider.GetLearningPathsAsync(ct).ConfigureAwait(false);
        var source = $"plugin:{provider.Id}";
        var bundle = new ProviderBundle(
            [.. articles.Select(a => string.IsNullOrWhiteSpace(a.Source) || !a.Source.StartsWith("plugin:", StringComparison.Ordinal)
                ? a with { Source = source }
                : a)],
            [.. traits],
            [.. paths]);
        lock (_sync)
        {
            _providers[provider.Id] = bundle;
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> UnregisterProviderAsync(string providerId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            return ValueTask.FromResult(!string.IsNullOrWhiteSpace(providerId) && _providers.Remove(providerId));
        }
    }

    private List<KnowledgeArticle> SnapshotArticles()
    {
        lock (_sync)
        {
            return [.. _builtinArticles, .. _providers.Values.SelectMany(p => p.Articles)];
        }
    }

    private List<LearningPath> SnapshotPaths()
    {
        lock (_sync)
        {
            return [.. _builtinPaths, .. _providers.Values.SelectMany(p => p.Paths)];
        }
    }

    private static bool MatchesProtocol(KnowledgeArticle article, ProtocolId protocol)
    {
        if (string.IsNullOrWhiteSpace(article.Protocol))
        {
            return false;
        }

        return string.Equals(article.Protocol, protocol.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static double ScoreToken(KnowledgeArticle article, string token)
    {
        double score = 0;
        if (article.Title.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            score += 3;
        }

        if (article.Tags.Any(tag => tag.Contains(token, StringComparison.OrdinalIgnoreCase)))
        {
            score += 2;
        }

        foreach (var section in article.Sections)
        {
            if (section.Heading.Contains(token, StringComparison.OrdinalIgnoreCase)
                || section.Body.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                score += 1;
            }
        }

        return score;
    }

    private sealed record ProviderBundle(
        IReadOnlyList<KnowledgeArticle> Articles,
        IReadOnlyList<PacketTrait> Traits,
        IReadOnlyList<LearningPath> Paths);
}
