namespace NetLens.Modules.Knowledge;

using System.Text;
using NetLens.Kernel.Contracts;

/// <summary>
/// 离线回答组装（§14.4）：只使用已检索 / 已校验的引用片段拼装模板回答，每条事实附 <c>[n]</c> 引用；
/// 不调用外部模型（LLM 润色由上层按 <c>AllowLlm</c> 接入，本模块恒为离线）。
/// </summary>
internal static class OfflineAnswerComposer
{
    /// <summary>引用片段最大字符数（截断后仍保证为正文子串）。</summary>
    public const int MaxSnippetChars = 80;

    /// <summary>取小节片段（正文前缀，保证是正文子串）。</summary>
    public static string Snippet(KnowledgeSection section) =>
        section.Body.Length <= MaxSnippetChars ? section.Body : section.Body[..MaxSnippetChars];

    /// <summary>为文章生成一条引用（取首个小节）。</summary>
    public static KnowledgeCitation? Cite(KnowledgeArticle article)
    {
        var section = article.Sections.Count == 0 ? null : article.Sections[0];
        return section is null ? null : new KnowledgeCitation(article.Id, section.Id, article.Title, Snippet(section));
    }

    /// <summary>包特性回答。</summary>
    public static string ComposeTraits(
        IReadOnlyList<TraitMatch> matches,
        IReadOnlyList<KnowledgeCitation> citations,
        IReadOnlyList<string> topics)
    {
        var builder = new StringBuilder();
        builder.Append("本包特性（").Append(matches.Count).Append('）').Append('：');
        foreach (var match in matches)
        {
            builder.Append("\n- ").Append(match.Trait.Title).Append('：').Append(match.Trait.Description)
                .Append("（置信度 ").Append((int)Math.Round(match.Confidence * 100)).Append("%，证据：")
                .Append(match.EvidenceSummary).Append('）');
        }

        if (citations.Count > 0)
        {
            builder.Append("\n相关概念：");
            for (var i = 0; i < citations.Count; i++)
            {
                builder.Append('[').Append(i + 1).Append("] ").Append(citations[i].Title).Append('；');
            }

            builder.Length--;
        }

        if (topics.Count > 0)
        {
            builder.Append("\n进一步学习：").Append(string.Join("、", topics));
        }

        return builder.ToString();
    }

    /// <summary>检索 / 问答回答（每条事实附 [n] 引用）。</summary>
    public static string ComposeCitations(string heading, IReadOnlyList<KnowledgeCitation> citations, IReadOnlyList<string> topics)
    {
        var builder = new StringBuilder(heading);
        for (var i = 0; i < citations.Count; i++)
        {
            var citation = citations[i];
            builder.Append("\n[").Append(i + 1).Append("] ").Append(citation.Title).Append('：').Append(citation.Snippet);
        }

        if (topics.Count > 0)
        {
            builder.Append("\n相关主题：").Append(string.Join("、", topics));
        }

        return builder.ToString();
    }

    /// <summary>字段帮助回答。</summary>
    public static string ComposeFieldHelp(string fieldName, IReadOnlyList<KnowledgeCitation> citations)
    {
        var builder = new StringBuilder();
        builder.Append("字段 ").Append(fieldName).Append(" 相关解释：");
        for (var i = 0; i < citations.Count; i++)
        {
            builder.Append("\n[").Append(i + 1).Append("] ").Append(citations[i].Title).Append('：').Append(citations[i].Snippet);
        }

        return builder.ToString();
    }

    /// <summary>学习路径回答。</summary>
    public static string ComposeLearningPath(LearningPath path)
    {
        var builder = new StringBuilder();
        builder.Append("学习路径：").Append(path.Title).Append('（').Append(path.Level).Append('）');
        if (!string.IsNullOrWhiteSpace(path.Description))
        {
            builder.Append('\n').Append(path.Description);
        }

        builder.Append("\n步骤：");
        for (var i = 0; i < path.Steps.Count; i++)
        {
            var step = path.Steps[i];
            builder.Append('\n').Append(i + 1).Append(". ").Append(step.Title).Append('（').Append(step.TopicId).Append('）').Append('：').Append(step.Goal);
            if (step.ExerciseHints.Count > 0)
            {
                builder.Append("；练习：").Append(string.Join("；", step.ExerciseHints));
            }
        }

        return builder.ToString();
    }
}
