namespace NetLens.Services.Knowledge;

using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Knowledge;

/// <summary>
/// 包知识助手服务门面（M18 / §5 / §14.4）：编排离线知识库、特性匹配、离线问答、引用校验与知识缺口记录；
/// 仅当 <see cref="PacketKnowledgeQuery.AllowLlm"/> 为真且注入 <see cref="IAiEngine"/> 时尝试 LLM 润色，
/// 失败自动回退离线答案（<c>KNW-2004</c>）；日志只记模式 / 耗时 / 数量，不记录问题原文与载荷。
/// </summary>
public sealed class PackKnowledgeService
{
    private const string Category = "NetLens.Services.Knowledge.PackKnowledgeService";
    private readonly IPackKnowledgeBase _knowledge;
    private readonly IPackTraitCatalog _traits;
    private readonly KnowledgeAssistant _assistant;
    private readonly KnowledgeLlmPolisher? _polisher;
    private readonly IClock _clock;
    private readonly ILogSink _log;

    /// <summary>构造服务门面。</summary>
    /// <param name="knowledge">知识库（内置 + 插件提供者）。</param>
    /// <param name="traits">特性匹配目录。</param>
    /// <param name="ai">可选 AI 引擎（为空时恒离线）。</param>
    /// <param name="clock">时钟（缺省系统时钟）。</param>
    /// <param name="log">日志接收器（缺省丢弃）。</param>
    public PackKnowledgeService(
        IPackKnowledgeBase knowledge,
        IPackTraitCatalog traits,
        IAiEngine? ai = null,
        IClock? clock = null,
        ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(traits);
        _knowledge = knowledge;
        _traits = traits;
        _assistant = new KnowledgeAssistant(knowledge, traits);
        _polisher = ai is null ? null : new KnowledgeLlmPolisher(ai, knowledge);
        _clock = clock ?? SystemClock.Instance;
        _log = log ?? NullLogSink.Instance;
    }

    /// <summary>执行一次知识查询（离线优先；<c>AllowLlm=true</c> 时可选润色，失败回退离线）。</summary>
    /// <param name="query">知识查询。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<KnowledgeAnswer> QueryAsync(PacketKnowledgeQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        var offline = await _assistant.QueryAsync(query, ct).ConfigureAwait(false);
        var answer = offline;
        if (query.AllowLlm && _polisher is not null)
        {
            try
            {
                answer = await _polisher.TryPolishAsync(query, offline, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                answer = offline with { Source = KnowledgeAnswerSource.LlmFallback, UsedLlm = false };
                Log(LogLevel.Warn, LogEvents.KnowledgeLlmFallback, $"LLM 润色异常已回退离线：{ex.GetType().Name}");
            }
        }

        if (answer.Source == KnowledgeAnswerSource.LlmFallback)
        {
            Log(LogLevel.Warn, LogEvents.KnowledgeLlmFallback, "LLM 润色不可用 / 校验不通过，已回退离线答案。");
        }

        if (answer.Gaps.Count > 0)
        {
            Log(LogLevel.Debug, LogEvents.KnowledgeGapRecorded, $"知识缺口 {answer.Gaps.Count} 项（模式 {answer.Mode}）。");
        }

        watch.Stop();
        Log(LogLevel.Info, LogEvents.KnowledgeQueryCompleted, $"知识查询完成：{answer.Mode}，引用 {answer.Citations.Count} 条，耗时 {watch.ElapsedMilliseconds}ms。");
        return answer;
    }

    /// <summary>按包 ID 匹配包特性；包 ID 非法返回 <see cref="ErrorKind.Validation"/>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<IReadOnlyList<TraitMatch>>> GetTraitsAsync(long packetId, CancellationToken ct = default)
    {
        if (packetId <= 0)
        {
            return Result<IReadOnlyList<TraitMatch>>.Failure(new ErrorInfo(ErrorKind.Validation, "knowledge.invalid_packet", $"包 ID 非法：{packetId}（应大于 0）。"));
        }

        var matches = await _traits.MatchAsync(packetId, ct).ConfigureAwait(false);
        Log(LogLevel.Info, LogEvents.KnowledgeTraitsMatched, $"包特性匹配：包 {packetId} 命中 {matches.Count} 条。");
        return Result<IReadOnlyList<TraitMatch>>.Success(matches);
    }

    /// <summary>按标识读取知识文章（未找到返回 <c>null</c>）。</summary>
    /// <param name="articleId">文章标识。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<KnowledgeArticle?> GetArticleAsync(string articleId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(articleId);
        return _knowledge.GetArticleAsync(articleId.Trim(), ct);
    }

    /// <summary>读取学习路径（按协议过滤，空表示全部）。</summary>
    /// <param name="protocol">协议过滤（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<IReadOnlyList<LearningPath>> GetLearningPathsAsync(string? protocol, CancellationToken ct = default) =>
        _knowledge.GetLearningPathsAsync(string.IsNullOrWhiteSpace(protocol) ? null : protocol.Trim(), ct);

    /// <summary>注册（或替换同 Id）插件知识包提供者。</summary>
    /// <param name="provider">知识包提供者。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask RegisterProviderAsync(IKnowledgeProvider provider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return _knowledge.RegisterProviderAsync(provider, ct);
    }

    /// <summary>当前知识缺口前 <paramref name="max"/> 项（去标识化计数，供面板展示）。</summary>
    /// <param name="max">最多返回条数。</param>
    public IReadOnlyList<KnowledgeGapSummary> GetGaps(int max = 10) =>
        [.. _assistant.Gaps.Snapshot().Take(Math.Max(0, max))];

    private void Log(LogLevel level, string eventId, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, level, Category, eventId, message));
}
