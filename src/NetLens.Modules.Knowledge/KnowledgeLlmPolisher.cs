namespace NetLens.Modules.Knowledge;

using NetLens.Kernel.Contracts;

/// <summary>LLM 润色选项。</summary>
/// <param name="Timeout">调用超时（缺省 8 秒）。</param>
/// <param name="MaxPromptChars">提示词上限字符数（缺省 6000）。</param>
/// <param name="MinOfflineConfidence">允许润色的离线回答最低置信度（缺省 0.4）。</param>
public sealed record KnowledgeLlmPolisherOptions(
    TimeSpan? Timeout = null,
    int MaxPromptChars = 6000,
    double MinOfflineConfidence = 0.4)
{
    /// <summary>生效的超时时间（缺省 8 秒）。</summary>
    public TimeSpan EffectiveTimeout => Timeout ?? TimeSpan.FromSeconds(8);
}

/// <summary>
/// 知识回答 LLM 润色（§14.4，可选）：仅当请求 <c>AllowLlm=true</c>、离线回答带有效引用且置信度达标时，
/// 把离线回答与引用片段交给 <see cref="IAiEngine"/> 润色语言；禁止引入引用外事实，输出仍经
/// <see cref="KnowledgeCitationVerifier"/> 复核；LLM 不可用 / 超时 / 校验不通过时立即回退离线答案
/// （<see cref="KnowledgeAnswerSource.LlmFallback"/>），不改写引用与置信度。
/// </summary>
public sealed class KnowledgeLlmPolisher
{
    private readonly IAiEngine _engine;
    private readonly IPackKnowledgeBase _knowledge;
    private readonly KnowledgeLlmPolisherOptions _options;

    /// <summary>构造润色器。</summary>
    /// <param name="engine">AI 引擎（可选 Provider / 离线回退实现）。</param>
    /// <param name="knowledge">知识库（复核引用）。</param>
    /// <param name="options">润色选项（缺省默认）。</param>
    public KnowledgeLlmPolisher(IAiEngine engine, IPackKnowledgeBase knowledge, KnowledgeLlmPolisherOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(knowledge);
        _options = options ?? new KnowledgeLlmPolisherOptions();
        if (_options.MaxPromptChars <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "提示词上限必须大于 0 字符。");
        }

        if (_options.MinOfflineConfidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "最低置信度必须在 0–1 之间。");
        }

        _engine = engine;
        _knowledge = knowledge;
    }

    /// <summary>尝试润色离线回答；任何失败均返回回退后的离线答案（不抛异常，取消除外）。</summary>
    /// <param name="query">原始知识查询。</param>
    /// <param name="offline">离线回答。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<KnowledgeAnswer> TryPolishAsync(PacketKnowledgeQuery query, KnowledgeAnswer offline, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(offline);
        ct.ThrowIfCancellationRequested();
        if (!query.AllowLlm
            || offline.Citations.Count == 0
            || offline.Confidence < _options.MinOfflineConfidence
            || string.IsNullOrWhiteSpace(offline.Answer))
        {
            return offline;
        }

        var prompt = BuildPrompt(query, offline);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.EffectiveTimeout);
        AiAnswer? response;
        try
        {
            response = await _engine.AskAsync(new AiQuestion(prompt), timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Fallback(offline);
        }

        if (response is null || !response.FromAi || string.IsNullOrWhiteSpace(response.Text))
        {
            return Fallback(offline);
        }

        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(offline.Citations, _knowledge, ct).ConfigureAwait(false);
        if (removed > 0 || kept.Count == 0)
        {
            return Fallback(offline);
        }

        var text = response.Text.Trim();
        if (!ContainsCitationMarker(text))
        {
            text = $"{text}{Environment.NewLine}{Environment.NewLine}{BuildCitationTrailer(kept)}";
        }

        return offline with
        {
            Answer = text,
            Citations = kept,
            UsedLlm = true,
            Source = KnowledgeAnswerSource.LlmPolished,
        };
    }

    private string BuildPrompt(PacketKnowledgeQuery query, KnowledgeAnswer offline)
    {
        var lines = new List<string>
        {
            "你是抓包分析助手。只能使用下面给出的离线回答与引用片段润色语言并归纳，禁止引入引用片段之外的事实；保留 [n] 引用编号。",
            $"问题：{query.Question ?? "（无）"}",
            $"离线回答：{offline.Answer}",
            "引用片段：",
        };
        for (var i = 0; i < offline.Citations.Count; i++)
        {
            var citation = offline.Citations[i];
            lines.Add($"[{i + 1}] 《{citation.Title}》{citation.Snippet}");
        }

        var prompt = string.Join('\n', lines);
        return prompt.Length <= _options.MaxPromptChars ? prompt : prompt[.._options.MaxPromptChars];
    }

    private static bool ContainsCitationMarker(string text) => text.Contains("[1]", StringComparison.Ordinal);

    private static string BuildCitationTrailer(IReadOnlyList<KnowledgeCitation> citations)
    {
        var lines = new List<string> { "参考：" };
        for (var i = 0; i < citations.Count; i++)
        {
            lines.Add($"[{i + 1}] 《{citations[i].Title}》");
        }

        return string.Join('\n', lines);
    }

    private static KnowledgeAnswer Fallback(KnowledgeAnswer offline) =>
        offline with { UsedLlm = false, Source = KnowledgeAnswerSource.LlmFallback };
}
