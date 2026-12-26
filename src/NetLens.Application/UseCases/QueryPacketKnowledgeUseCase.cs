namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Knowledge;

/// <summary>知识问答命令（任意模式）。</summary>
/// <param name="Query">知识查询 DTO。</param>
public sealed record AskPacketKnowledgeQuery(PacketKnowledgeQueryDto Query);

/// <summary>查询某包的特性命中。</summary>
/// <param name="PacketId">包 ID。</param>
public sealed record GetPacketTraitsQuery(long PacketId);

/// <summary>字段帮助查询。</summary>
/// <param name="Protocol">协议名（可空）。</param>
/// <param name="FieldName">字段名。</param>
/// <param name="Value">字段值（可选）。</param>
public sealed record GetFieldHelpQuery(string Protocol, string FieldName, string? Value = null);

/// <summary>学习路径查询。</summary>
/// <param name="Protocol">协议名（可空 = 全部）。</param>
public sealed record GetLearningPathQuery(string? Protocol = null);

/// <summary>
/// 用例：包知识助手统一入口（§6.1 / §14.4 <c>QueryPacketKnowledgeUseCase</c>）：
/// 问知识 / 查特性 / 字段帮助 / 学习路径，统一经 <see cref="PackKnowledgeService"/>（离线优先，
/// <c>AllowLlm=true</c> 才尝试润色；引用校验已由服务完成）；未命中由服务记录知识缺口。
/// </summary>
public sealed class QueryPacketKnowledgeUseCase
{
    private readonly PackKnowledgeService _knowledge;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="knowledge">包知识服务门面。</param>
    /// <param name="runner">用例执行器。</param>
    public QueryPacketKnowledgeUseCase(PackKnowledgeService knowledge, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(runner);
        _knowledge = knowledge;
        _runner = runner;
    }

    /// <summary>按 DTO 执行一次知识查询。</summary>
    /// <param name="command">查询命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<KnowledgeAnswerDto>> AskAsync(AskPacketKnowledgeQuery command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "ask-packet-knowledge",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var dto = command.Query ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.knowledge.invalid_query", "知识查询不能为空。"));
                var query = FromDto(dto);
                var answer = await _knowledge.QueryAsync(query, token).ConfigureAwait(false);
                return Result<KnowledgeAnswerDto>.Success(ToDto(answer));
            },
            ct);
    }

    /// <summary>按包 ID 查询特性命中。</summary>
    /// <param name="query">特性查询。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<TraitMatchDto>>> GetTraitsAsync(GetPacketTraitsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _runner.RunAsync(
            "get-packet-traits",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var result = await _knowledge.GetTraitsAsync(query.PacketId, token).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    throw new NetLensException(result.Error ?? new ErrorInfo(ErrorKind.Validation, "app.knowledge.invalid_packet", "包 ID 非法。"));
                }

                IReadOnlyList<TraitMatchDto> list = [.. (result.Value ?? []).Select(ToDto)];
                return Result<IReadOnlyList<TraitMatchDto>>.Success(list);
            },
            ct);
    }

    /// <summary>字段帮助：按协议 + 字段名检索字段知识（带引用；未命中记录缺口）。</summary>
    /// <param name="query">字段帮助查询。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<KnowledgeAnswerDto>> GetFieldHelpAsync(GetFieldHelpQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _runner.RunAsync(
            "get-field-help",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var field = (query.FieldName ?? string.Empty).Trim();
                if (field.Length == 0)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.knowledge.field_required", "字段名不能为空。"));
                }

                var protocol = ParseProtocol(query.Protocol);
                var answer = await _knowledge.QueryAsync(
                    new PacketKnowledgeQuery(
                        KnowledgeQueryMode.FieldHelp,
                        Question: $"字段 {field}",
                        Protocol: protocol,
                        FieldFilterName: field,
                        FieldValue: string.IsNullOrWhiteSpace(query.Value) ? null : query.Value.Trim(),
                        MaxCitations: 3),
                    token).ConfigureAwait(false);
                return Result<KnowledgeAnswerDto>.Success(ToDto(answer));
            },
            ct);
    }

    /// <summary>学习路径（按协议过滤；空表示全部）。</summary>
    /// <param name="query">学习路径查询。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<KnowledgeAnswerDto>> GetLearningPathAsync(GetLearningPathQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _runner.RunAsync(
            "get-learning-path",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var protocol = ParseProtocol(query.Protocol);
                var answer = await _knowledge.QueryAsync(
                    new PacketKnowledgeQuery(
                        KnowledgeQueryMode.LearningPath,
                        Protocol: protocol,
                        MaxCitations: 6),
                    token).ConfigureAwait(false);
                return Result<KnowledgeAnswerDto>.Success(ToDto(answer));
            },
            ct);
    }

    /// <summary>直接读取学习路径列表（面板展示 / CLI 用）。</summary>
    /// <param name="protocol">协议过滤（空 = 全部）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<LearningPathDto>>> ListLearningPathsAsync(string? protocol, CancellationToken ct) =>
        _runner.RunAsync(
            "list-learning-paths",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var paths = await _knowledge.GetLearningPathsAsync(ParseProtocol(protocol)?.ToString(), token).ConfigureAwait(false);
                IReadOnlyList<LearningPathDto> list =
                [
                    .. paths.Select(path => new LearningPathDto(
                        path.Id,
                        path.Title,
                        path.Protocol,
                        path.Description,
                        path.Level,
                        [.. path.Steps.Select(step => new LearningStepDto(step.TopicId, step.Title, step.Goal, step.PrerequisiteTopicIds, step.ExerciseHints))])),
                ];
                return Result<IReadOnlyList<LearningPathDto>>.Success(list);
            },
            ct);

    /// <summary>最近知识缺口（去标识化计数，供面板展示）。</summary>
    /// <param name="max">最多条数。</param>
    public IReadOnlyList<KnowledgeGapSummary> GetGaps(int max = 10) => _knowledge.GetGaps(max);

    private static PacketKnowledgeQuery FromDto(PacketKnowledgeQueryDto dto)
    {
        if (!Enum.TryParse<KnowledgeQueryMode>(dto.Mode?.Trim(), ignoreCase: true, out var mode) || !Enum.IsDefined(mode))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.knowledge.invalid_mode", $"不支持的知识查询模式：{dto.Mode}（可用 traits / search / ask / fieldhelp / learningpath）。"));
        }

        if (mode == KnowledgeQueryMode.Traits && dto.PacketId is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.knowledge.packet_required", "特性模式需要指定包 ID。"));
        }

        return new PacketKnowledgeQuery(
            mode,
            dto.Question,
            dto.PacketId,
            ParseProtocol(dto.Protocol),
            dto.FieldFilterName,
            dto.FieldValue,
            dto.TopicId,
            dto.AllowLlm,
            dto.MaxCitations,
            dto.MaxTraits);
    }

    private static ProtocolId? ParseProtocol(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (!Enum.TryParse<ProtocolId>(value, ignoreCase: true, out var protocol) || !Enum.IsDefined(protocol))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.knowledge.invalid_protocol", $"不支持的协议：{text}。"));
        }

        return protocol;
    }

    private static KnowledgeAnswerDto ToDto(KnowledgeAnswer answer) =>
        new(
            answer.Mode.ToString().ToLowerInvariant(),
            answer.Answer,
            [.. answer.Citations.Select(citation => new KnowledgeCitationDto(citation.ArticleId, citation.SectionId, citation.Title, citation.Snippet))],
            [.. answer.Traits.Select(ToDto)],
            answer.SuggestedTopicIds,
            answer.Gaps,
            answer.Confidence,
            answer.UsedLlm,
            answer.Source switch
            {
                KnowledgeAnswerSource.LlmPolished => "llm-polished",
                KnowledgeAnswerSource.LlmFallback => "llm-fallback",
                _ => "offline",
            });

    private static TraitMatchDto ToDto(TraitMatch match) =>
        new(
            match.Trait.Id,
            match.Trait.Protocol.ToString().ToLowerInvariant(),
            match.Trait.Category.ToString().ToLowerInvariant(),
            match.Trait.Title,
            match.Trait.Description,
            match.Confidence,
            match.EvidenceSummary,
            match.Evidence.Kind,
            match.Evidence.Value);
}
