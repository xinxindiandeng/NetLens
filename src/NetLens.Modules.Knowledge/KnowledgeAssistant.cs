namespace NetLens.Modules.Knowledge;

using NetLens.Kernel.Contracts;

/// <summary>
/// 知识助手编排（§14.4 离线优先）：按 <see cref="KnowledgeQueryMode"/> 路由到特性匹配 / 检索 / 问答 / 字段帮助 / 学习路径，
/// 回答只使用已校验引用片段，未命中记录知识缺口；不调用 LLM（<c>AllowLlm</c> 保留给上层润色接入）。
/// </summary>
public sealed class KnowledgeAssistant
{
    /// <summary>特性匹配最低置信度（低于该值过滤）。</summary>
    public const double MinTraitConfidence = 0.55;

    private readonly IPackKnowledgeBase _knowledge;
    private readonly IPackTraitCatalog _traits;
    private readonly KnowledgeGapRecorder _gaps;

    /// <summary>创建知识助手。</summary>
    /// <param name="knowledge">知识库。</param>
    /// <param name="traits">特性目录。</param>
    /// <param name="gaps">知识缺口记录器（缺省新建）。</param>
    public KnowledgeAssistant(IPackKnowledgeBase knowledge, IPackTraitCatalog traits, KnowledgeGapRecorder? gaps = null)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(traits);
        _knowledge = knowledge;
        _traits = traits;
        _gaps = gaps ?? new KnowledgeGapRecorder();
    }

    /// <summary>知识缺口记录器。</summary>
    public KnowledgeGapRecorder Gaps => _gaps;

    /// <summary>执行一次知识查询。</summary>
    public ValueTask<KnowledgeAnswer> QueryAsync(PacketKnowledgeQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.Mode switch
        {
            KnowledgeQueryMode.Traits => QueryTraitsAsync(query, ct),
            KnowledgeQueryMode.Search => QuerySearchAsync(query, ct),
            KnowledgeQueryMode.Ask => QueryAskAsync(query, ct),
            KnowledgeQueryMode.FieldHelp => QueryFieldHelpAsync(query, ct),
            KnowledgeQueryMode.LearningPath => QueryLearningPathAsync(query, ct),
            _ => ValueTask.FromResult(EmptyAnswer(query.Mode, "未知的知识查询模式。", "mode:unknown")),
        };
    }

    private async ValueTask<KnowledgeAnswer> QueryTraitsAsync(PacketKnowledgeQuery query, CancellationToken ct)
    {
        if (query.PacketId is not { } packetId)
        {
            _gaps.Record("traits:packet-missing");
            return EmptyAnswer(KnowledgeQueryMode.Traits, "未指定封包，无法提取包特性。", "traits:packet-missing");
        }

        var matches = await _traits.MatchAsync(packetId, ct).ConfigureAwait(false);
        var filtered = matches
            .Where(match => match.Confidence >= MinTraitConfidence)
            .OrderByDescending(match => match.Confidence)
            .ThenBy(match => match.Trait.Id, StringComparer.Ordinal)
            .Take(Math.Max(1, query.MaxTraits))
            .ToList();
        if (filtered.Count == 0)
        {
            var gap = $"traits:{packetId}";
            _gaps.Record(gap);
            return new KnowledgeAnswer(
                KnowledgeQueryMode.Traits,
                "该包未匹配到内置特性（未编造结论）。",
                [],
                [],
                [],
                [gap],
                0.15,
                false,
                KnowledgeAnswerSource.Offline);
        }

        var topics = filtered
            .Select(match => match.Trait.TopicId)
            .Where(topic => !string.IsNullOrWhiteSpace(topic))
            .Select(topic => topic!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var rawCitations = new List<KnowledgeCitation>();
        foreach (var topic in topics.Take(Math.Max(1, query.MaxCitations)))
        {
            var article = await _knowledge.GetArticleAsync(topic, ct).ConfigureAwait(false);
            var citation = article is null ? null : OfflineAnswerComposer.Cite(article);
            if (citation is not null)
            {
                rawCitations.Add(citation);
            }
        }

        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(rawCitations, _knowledge, ct).ConfigureAwait(false);
        var gaps = new List<string>();
        if (removed > 0)
        {
            gaps.Add($"引用已剔除 {removed} 条");
        }

        var answer = OfflineAnswerComposer.ComposeTraits(filtered, kept, topics);
        var confidence = Clamp(filtered.Average(match => match.Confidence));
        return new KnowledgeAnswer(
            KnowledgeQueryMode.Traits,
            answer,
            kept,
            filtered,
            topics,
            gaps,
            confidence,
            false,
            KnowledgeAnswerSource.Offline);
    }

    private async ValueTask<KnowledgeAnswer> QuerySearchAsync(PacketKnowledgeQuery query, CancellationToken ct)
    {
        var max = Math.Clamp(query.MaxCitations, 1, 20);
        var articles = await _knowledge.SearchAsync(
            new KnowledgeQuery(Text: query.Question, Protocol: query.Protocol, MaxResults: max),
            ct).ConfigureAwait(false);
        if (articles.Count == 0)
        {
            _gaps.Record(query.Question);
            return EmptyAnswer(KnowledgeQueryMode.Search, "知识库暂无匹配条目（已记录盲区）。", "search:no-match");
        }

        var rawCitations = articles
            .Select(OfflineAnswerComposer.Cite)
            .Where(citation => citation is not null)
            .Select(citation => citation!)
            .ToList();
        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(rawCitations, _knowledge, ct).ConfigureAwait(false);
        var topics = articles.Select(a => a.Id).Distinct(StringComparer.Ordinal).Take(5).ToList();
        var gaps = new List<string>();
        if (removed > 0)
        {
            gaps.Add($"引用已剔除 {removed} 条");
        }

        var answer = OfflineAnswerComposer.ComposeCitations($"检索结果（{articles.Count}）：", kept, topics);
        return new KnowledgeAnswer(
            KnowledgeQueryMode.Search,
            answer,
            kept,
            [],
            topics,
            gaps,
            Clamp(0.4 + (0.1 * kept.Count) - (removed > 0 ? 0.1 : 0)),
            false,
            KnowledgeAnswerSource.Offline);
    }

    private async ValueTask<KnowledgeAnswer> QueryAskAsync(PacketKnowledgeQuery query, CancellationToken ct)
    {
        var max = Math.Clamp(query.MaxCitations, 1, 10);
        var articles = await _knowledge.SearchAsync(
            new KnowledgeQuery(Text: query.Question, Protocol: query.Protocol, MaxResults: max),
            ct).ConfigureAwait(false);
        if (articles.Count == 0)
        {
            _gaps.Record(query.Question);
            return EmptyAnswer(
                KnowledgeQueryMode.Ask,
                "知识库暂无直接条目（已记录盲区），可尝试更具体的关键词或协议名。",
                KnowledgeGapRecorder.Normalize(query.Question));
        }

        var rawCitations = articles
            .Select(OfflineAnswerComposer.Cite)
            .Where(citation => citation is not null)
            .Select(citation => citation!)
            .ToList();
        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(rawCitations, _knowledge, ct).ConfigureAwait(false);
        if (kept.Count == 0)
        {
            _gaps.Record(query.Question);
            return EmptyAnswer(
                KnowledgeQueryMode.Ask,
                "知识库暂无直接条目（引用校验未通过，已记录盲区）。",
                KnowledgeGapRecorder.Normalize(query.Question));
        }

        var topics = articles.Select(a => a.Id).Distinct(StringComparer.Ordinal).Take(5).ToList();
        var gaps = new List<string>();
        if (removed > 0)
        {
            gaps.Add($"引用已剔除 {removed} 条");
        }

        var answer = OfflineAnswerComposer.ComposeCitations("离线回答（知识库引用）：", kept, topics);
        return new KnowledgeAnswer(
            KnowledgeQueryMode.Ask,
            answer,
            kept,
            [],
            topics,
            gaps,
            Clamp(0.4 + (0.1 * kept.Count) - (removed > 0 ? 0.1 : 0)),
            false,
            KnowledgeAnswerSource.Offline);
    }

    private async ValueTask<KnowledgeAnswer> QueryFieldHelpAsync(PacketKnowledgeQuery query, CancellationToken ct)
    {
        var fieldName = string.IsNullOrWhiteSpace(query.FieldFilterName) ? query.Question : query.FieldFilterName;
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return EmptyAnswer(KnowledgeQueryMode.FieldHelp, "未指定字段名。", "field:missing");
        }

        var articles = await _knowledge.SearchAsync(
            new KnowledgeQuery(Text: fieldName, Protocol: query.Protocol, MaxResults: 3),
            ct).ConfigureAwait(false);
        if (articles.Count == 0)
        {
            var gap = $"field:{fieldName.Trim()}";
            _gaps.Record(gap);
            return new KnowledgeAnswer(
                KnowledgeQueryMode.FieldHelp,
                $"暂无该字段知识（{fieldName.Trim()} 未收录，未编造）。",
                [],
                [],
                [],
                [gap],
                0.05,
                false,
                KnowledgeAnswerSource.Offline);
        }

        var rawCitations = articles
            .Select(OfflineAnswerComposer.Cite)
            .Where(citation => citation is not null)
            .Select(citation => citation!)
            .ToList();
        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(rawCitations, _knowledge, ct).ConfigureAwait(false);
        var gaps = new List<string>();
        if (removed > 0)
        {
            gaps.Add($"引用已剔除 {removed} 条");
        }

        var answer = OfflineAnswerComposer.ComposeFieldHelp(fieldName.Trim(), kept);
        return new KnowledgeAnswer(
            KnowledgeQueryMode.FieldHelp,
            answer,
            kept,
            [],
            articles.Select(a => a.Id).Distinct(StringComparer.Ordinal).Take(3).ToList(),
            gaps,
            Clamp(0.5 + (0.1 * kept.Count)),
            false,
            KnowledgeAnswerSource.Offline);
    }

    private async ValueTask<KnowledgeAnswer> QueryLearningPathAsync(PacketKnowledgeQuery query, CancellationToken ct)
    {
        var paths = await _knowledge.GetLearningPathsAsync(query.Protocol?.ToString(), ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(query.TopicId))
        {
            var topicId = query.TopicId.Trim();
            var matched = paths.Where(path => path.Steps.Any(step => string.Equals(step.TopicId, topicId, StringComparison.Ordinal))).ToList();
            if (matched.Count > 0)
            {
                paths = matched;
            }
        }

        if (paths.Count == 0)
        {
            var gap = $"path:{query.Protocol?.ToString() ?? "any"}";
            _gaps.Record(gap);
            return new KnowledgeAnswer(
                KnowledgeQueryMode.LearningPath,
                "暂无该协议的学习路径。",
                [],
                [],
                [],
                [gap],
                0.1,
                false,
                KnowledgeAnswerSource.Offline);
        }

        var path = paths[0];
        var topics = path.Steps.Select(step => step.TopicId).Distinct(StringComparer.Ordinal).ToList();
        var rawCitations = new List<KnowledgeCitation>();
        foreach (var topic in topics.Take(Math.Max(1, query.MaxCitations)))
        {
            var article = await _knowledge.GetArticleAsync(topic, ct).ConfigureAwait(false);
            var citation = article is null ? null : OfflineAnswerComposer.Cite(article);
            if (citation is not null)
            {
                rawCitations.Add(citation);
            }
        }

        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(rawCitations, _knowledge, ct).ConfigureAwait(false);
        var gaps = new List<string>();
        if (removed > 0)
        {
            gaps.Add($"引用已剔除 {removed} 条");
        }

        return new KnowledgeAnswer(
            KnowledgeQueryMode.LearningPath,
            OfflineAnswerComposer.ComposeLearningPath(path),
            kept,
            [],
            topics,
            gaps,
            0.85,
            false,
            KnowledgeAnswerSource.Offline);
    }

    private static KnowledgeAnswer EmptyAnswer(KnowledgeQueryMode mode, string answer, string gap) =>
        new(mode, answer, [], [], [], [gap], 0.05, false, KnowledgeAnswerSource.Offline);

    private static double Clamp(double value) => Math.Clamp(value, 0.0, 0.95);
}
