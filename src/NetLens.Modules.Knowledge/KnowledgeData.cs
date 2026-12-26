namespace NetLens.Modules.Knowledge;

using System.Reflection;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 内嵌离线知识数据（<c>kb/*.json</c> 嵌入资源）：加载协议 / 字段 / 常见包 / 故障文章、特性条目与学习路径，
/// 统一校验 Id 唯一、必需字段非空与总大小 ≤ 180 KB（§14.4 构建门禁的运行期兜底）。
/// </summary>
internal sealed class KnowledgeData
{
    /// <summary>知识包总大小上限（与 §14.4 一致）。</summary>
    public const int MaxTotalBytes = 180 * 1024;

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static readonly Lazy<KnowledgeData> Instance = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly DateTimeOffset BuiltInUpdatedAt = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private KnowledgeData(
        IReadOnlyList<KnowledgeArticle> articles,
        IReadOnlyList<PacketTrait> traits,
        IReadOnlyList<LearningPath> paths,
        int totalBytes)
    {
        Articles = articles;
        Traits = traits;
        Paths = paths;
        TotalBytes = totalBytes;
    }

    /// <summary>内置文章（协议 / 字段 / 常见包 / 故障）。</summary>
    public IReadOnlyList<KnowledgeArticle> Articles { get; }

    /// <summary>内置包特性条目。</summary>
    public IReadOnlyList<PacketTrait> Traits { get; }

    /// <summary>内置学习路径。</summary>
    public IReadOnlyList<LearningPath> Paths { get; }

    /// <summary>内嵌 JSON 总字节数。</summary>
    public int TotalBytes { get; }

    /// <summary>共享实例（首次访问加载）。</summary>
    public static KnowledgeData Shared => Instance.Value;

    private static KnowledgeData Load()
    {
        var assembly = typeof(KnowledgeData).Assembly;
        var totalBytes = 0;
        var articles = new List<KnowledgeArticle>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (file, category) in new[]
        {
            ("protocols.json", "protocol"),
            ("fields.json", "field"),
            ("common-packets.json", "common-packet"),
            ("troubleshooting.json", "troubleshooting"),
        })
        {
            var bytes = ReadResource(assembly, file);
            totalBytes += bytes.Length;
            var dtos = JsonSerializer.Deserialize<List<ArticleDto>>(bytes, Options) ?? [];
            foreach (var dto in dtos)
            {
                var article = ToArticle(dto, category, file, ids);
                articles.Add(article);
            }
        }

        var traitBytes = ReadResource(assembly, "traits.json");
        totalBytes += traitBytes.Length;
        var traitDtos = JsonSerializer.Deserialize<List<TraitDto>>(traitBytes, Options) ?? [];
        var traits = new List<PacketTrait>();
        foreach (var dto in traitDtos)
        {
            var id = RequireText(dto.Id, "traits.json", "id");
            if (!ids.Add(id))
            {
                throw new InvalidOperationException($"知识数据 Id 重复：{id}");
            }

            traits.Add(new PacketTrait(
                id,
                ParseProtocol(dto.Protocol),
                ParseCategory(dto.Category, id),
                RequireText(dto.Title, id, "title"),
                RequireText(dto.Description, id, "description"),
                dto.Tags ?? [],
                dto.TopicId,
                dto.Reference));
        }

        var pathBytes = ReadResource(assembly, "learning-paths.json");
        totalBytes += pathBytes.Length;
        var pathDtos = JsonSerializer.Deserialize<List<PathDto>>(pathBytes, Options) ?? [];
        var paths = new List<LearningPath>();
        foreach (var dto in pathDtos)
        {
            var id = RequireText(dto.Id, "learning-paths.json", "id");
            if (!ids.Add(id))
            {
                throw new InvalidOperationException($"知识数据 Id 重复：{id}");
            }

            var steps = (dto.Steps ?? []).Select(step => new LearningStep(
                RequireText(step.TopicId, id, "steps.topicId"),
                RequireText(step.Title, id, "steps.title"),
                RequireText(step.Goal, id, "steps.goal"),
                step.Prerequisites ?? [],
                step.Exercises ?? [])).ToList();
            if (steps.Count == 0)
            {
                throw new InvalidOperationException($"学习路径缺少步骤：{id}");
            }

            paths.Add(new LearningPath(
                id,
                RequireText(dto.Title, id, "title"),
                dto.Protocol,
                dto.Description ?? string.Empty,
                steps,
                string.IsNullOrWhiteSpace(dto.Level) ? "Intro" : dto.Level!));
        }

        if (totalBytes > MaxTotalBytes)
        {
            throw new InvalidOperationException($"知识数据超过体积上限：{totalBytes} > {MaxTotalBytes} 字节");
        }

        return new KnowledgeData(articles, traits, paths, totalBytes);
    }

    private static KnowledgeArticle ToArticle(ArticleDto dto, string category, string file, HashSet<string> ids)
    {
        var id = RequireText(dto.Id, file, "id");
        if (!ids.Add(id))
        {
            throw new InvalidOperationException($"知识数据 Id 重复：{id}");
        }

        var sections = (dto.Sections ?? []).Select(section => new KnowledgeSection(
            RequireText(section.Id, id, "sections.id"),
            RequireText(section.Heading, id, "sections.heading"),
            RequireText(section.Body, id, "sections.body"),
            section.Order,
            section.Reference)).ToList();
        if (sections.Count == 0)
        {
            throw new InvalidOperationException($"知识文章缺少小节：{id}");
        }

        var tags = (dto.Tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        if (!string.IsNullOrWhiteSpace(dto.FieldName))
        {
            tags.Add(dto.FieldName!);
        }

        var protocol = dto.Protocol;
        if (!string.IsNullOrWhiteSpace(protocol) && Enum.TryParse<ProtocolId>(protocol, ignoreCase: true, out var parsed))
        {
            protocol = parsed.ToString();
        }

        return new KnowledgeArticle(
            id,
            RequireText(dto.Title, id, "title"),
            protocol,
            string.IsNullOrWhiteSpace(dto.Category) ? category : dto.Category!,
            sections,
            tags,
            dto.Rfc,
            dto.RelatedTopicIds,
            "builtin",
            "1.0.0",
            BuiltInUpdatedAt);
    }

    private static byte[] ReadResource(Assembly assembly, string file)
    {
        var suffix = ".kb." + file;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"缺少内嵌知识资源：kb/{file}");
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"无法打开内嵌知识资源：kb/{file}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string RequireText(string? value, string owner, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"知识数据 {owner} 缺少必需字段 {field}")
            : value.Trim();

    private static ProtocolId ParseProtocol(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Enum.TryParse<ProtocolId>(value, ignoreCase: true, out var protocol)
            ? protocol
            : ProtocolId.Unknown;

    private static TraitCategory ParseCategory(string? value, string owner) =>
        !string.IsNullOrWhiteSpace(value) && Enum.TryParse<TraitCategory>(value, ignoreCase: true, out var category)
            ? category
            : throw new InvalidOperationException($"特性 {owner} 类别无效：{value}");

    private sealed record ArticleDto(
        string? Id,
        string? Title,
        string? Protocol,
        string? Category,
        string? FieldName,
        IReadOnlyList<string>? Tags,
        string? Rfc,
        IReadOnlyList<string>? RelatedTopicIds,
        IReadOnlyList<SectionDto>? Sections);

    private sealed record SectionDto(string? Id, string? Heading, string? Body, int Order, string? Reference);

    private sealed record TraitDto(
        string? Id,
        string? Protocol,
        string? Category,
        string? Title,
        string? Description,
        IReadOnlyList<string>? Tags,
        string? TopicId,
        string? Reference);

    private sealed record PathDto(
        string? Id,
        string? Title,
        string? Protocol,
        string? Level,
        string? Description,
        IReadOnlyList<StepDto>? Steps);

    private sealed record StepDto(
        string? TopicId,
        string? Title,
        string? Goal,
        IReadOnlyList<string>? Prerequisites,
        IReadOnlyList<string>? Exercises);
}
