namespace NetLens.Modules.Knowledge;

using System.Text;

/// <summary>离线关键词切分：ASCII 词按空白 / 标点切分，CJK 连续串补充 2-gram（不依赖外部分词库）。</summary>
internal static class KnowledgeTextTokenizer
{
    /// <summary>切分文本为小写关键词集合（去重、保持首次出现顺序）。</summary>
    public static IReadOnlyList<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ascii = new StringBuilder();
        var cjk = new StringBuilder();

        void FlushAscii()
        {
            if (ascii.Length >= 2)
            {
                Add(ascii.ToString());
            }

            ascii.Clear();
        }

        void FlushCjk()
        {
            var run = cjk.ToString();
            cjk.Clear();
            if (run.Length == 0)
            {
                return;
            }

            if (run.Length == 1)
            {
                Add(run);
                return;
            }

            for (var i = 0; i < run.Length - 1; i++)
            {
                Add(run.Substring(i, 2));
            }
        }

        void Add(string token)
        {
            var normalized = token.ToLowerInvariant();
            if (seen.Add(normalized))
            {
                tokens.Add(normalized);
            }
        }

        foreach (var ch in text)
        {
            if (IsCjk(ch))
            {
                FlushAscii();
                cjk.Append(ch);
            }
            else if (char.IsAsciiLetterOrDigit(ch))
            {
                FlushCjk();
                ascii.Append(ch);
            }
            else
            {
                FlushAscii();
                FlushCjk();
            }
        }

        FlushAscii();
        FlushCjk();
        return tokens;
    }

    private static bool IsCjk(char ch) =>
        ch is >= '\u4e00' and <= '\u9fff';
}
