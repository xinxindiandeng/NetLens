namespace NetLens.Services.Codec;

using System.Text;

/// <summary>
/// 行级差异纯函数（主文档 §5 <c>CodecService.Diff</c>）：按行做 LCS 差异，把相邻差异合并成块并输出统一 diff 文本；
/// 公共前后缀先剥离，中间段再算 LCS，避免大段相同内容拖慢比对。
/// </summary>
public static class LineDiff
{
    /// <summary>差异块类型。</summary>
    public enum BlockKind
    {
        /// <summary>两侧一致。</summary>
        Equal,

        /// <summary>有差异（左侧删除 + 右侧新增）。</summary>
        Change,
    }

    /// <summary>差异块：左右起始行与行数（0 起；<see cref="BlockKind.Equal"/> 两侧行数相同）。</summary>
    /// <param name="Kind">块类型。</param>
    /// <param name="LeftStart">左侧起始行号（0 起）。</param>
    /// <param name="LeftCount">左侧行数。</param>
    /// <param name="RightStart">右侧起始行号（0 起）。</param>
    /// <param name="RightCount">右侧行数。</param>
    public sealed record DiffBlock(BlockKind Kind, int LeftStart, int LeftCount, int RightStart, int RightCount);

    /// <summary>比对结果：两侧行、差异块与增删计数。</summary>
    /// <param name="LeftLines">左侧行（已按 <c>\n</c> 切分）。</param>
    /// <param name="RightLines">右侧行。</param>
    /// <param name="Blocks">差异块（按行号升序，完整覆盖两侧）。</param>
    /// <param name="Added">右侧新增行数。</param>
    /// <param name="Removed">左侧删除行数。</param>
    /// <param name="Identical">两侧是否完全一致。</param>
    public sealed record DiffResult(
        IReadOnlyList<string> LeftLines,
        IReadOnlyList<string> RightLines,
        IReadOnlyList<DiffBlock> Blocks,
        int Added,
        int Removed,
        bool Identical)
    {
        /// <summary>差异块数量（不含相同块）。</summary>
        public int ChangedBlocks => Blocks.Count(static block => block.Kind == BlockKind.Change);

        /// <summary>生成统一 diff 文本；<paramref name="hideEqual"/> 为 <c>true</c> 时省略相同行。</summary>
        /// <param name="hideEqual">是否隐藏无差异行。</param>
        public string UnifiedText(bool hideEqual = false) => LineDiff.FormatUnified(this, hideEqual);
    }

    /// <summary>按行比对两侧文本（<c>\r\n</c> / <c>\r</c> 统一为 <c>\n</c>；空串视为 0 行）。</summary>
    /// <param name="left">左侧文本。</param>
    /// <param name="right">右侧文本。</param>
    public static DiffResult Compare(string? left, string? right)
    {
        var leftLines = SplitLines(left);
        var rightLines = SplitLines(right);
        var blocks = new List<DiffBlock>();

        var prefix = 0;
        while (prefix < leftLines.Length && prefix < rightLines.Length &&
               string.Equals(leftLines[prefix], rightLines[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < leftLines.Length - prefix && suffix < rightLines.Length - prefix &&
               string.Equals(leftLines[leftLines.Length - 1 - suffix], rightLines[rightLines.Length - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        AddBlock(blocks, new DiffBlock(BlockKind.Equal, 0, prefix, 0, prefix));
        var leftMid = leftLines.AsSpan(prefix, leftLines.Length - prefix - suffix).ToArray();
        var rightMid = rightLines.AsSpan(prefix, rightLines.Length - prefix - suffix).ToArray();
        foreach (var block in CompareMiddle(leftMid, rightMid, prefix, prefix))
        {
            AddBlock(blocks, block);
        }

        AddBlock(blocks, new DiffBlock(
            BlockKind.Equal,
            leftLines.Length - suffix,
            suffix,
            rightLines.Length - suffix,
            suffix));

        var added = 0;
        var removed = 0;
        foreach (var block in blocks)
        {
            if (block.Kind != BlockKind.Change)
            {
                continue;
            }

            added += block.RightCount;
            removed += block.LeftCount;
        }

        return new DiffResult(leftLines, rightLines, blocks, added, removed, added == 0 && removed == 0);
    }

    /// <summary>生成统一 diff 文本（含 <c>--- 左</c> / <c>+++ 右</c> 头；相同行前缀两个空格，删除 <c>- </c>，新增 <c>+ </c>）。</summary>
    /// <param name="result">比对结果。</param>
    /// <param name="hideEqual">是否隐藏无差异行。</param>
    public static string FormatUnified(DiffResult result, bool hideEqual = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        var builder = new StringBuilder();
        builder.Append("--- 左\n+++ 右\n");
        if (result.Identical)
        {
            builder.Append("（两侧内容一致）\n");
            return builder.ToString();
        }

        foreach (var block in result.Blocks)
        {
            if (block.Kind == BlockKind.Equal)
            {
                if (hideEqual)
                {
                    continue;
                }

                for (var i = 0; i < block.LeftCount; i++)
                {
                    builder.Append("  ").Append(result.LeftLines[block.LeftStart + i]).Append('\n');
                }

                continue;
            }

            builder.Append("@@ -").Append(block.LeftStart + 1).Append(',').Append(block.LeftCount)
                .Append(" +").Append(block.RightStart + 1).Append(',').Append(block.RightCount).Append(" @@\n");
            for (var i = 0; i < block.LeftCount; i++)
            {
                builder.Append("- ").Append(result.LeftLines[block.LeftStart + i]).Append('\n');
            }

            for (var i = 0; i < block.RightCount; i++)
            {
                builder.Append("+ ").Append(result.RightLines[block.RightStart + i]).Append('\n');
            }
        }

        return builder.ToString();
    }

    private static string[] SplitLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
    }

    private static List<DiffBlock> CompareMiddle(string[] left, string[] right, int leftOffset, int rightOffset)
    {
        var blocks = new List<DiffBlock>();
        var n = left.Length;
        var m = right.Length;
        if (n == 0 && m == 0)
        {
            return blocks;
        }

        if (n == 0)
        {
            blocks.Add(new DiffBlock(BlockKind.Change, leftOffset, 0, rightOffset, m));
            return blocks;
        }

        if (m == 0)
        {
            blocks.Add(new DiffBlock(BlockKind.Change, leftOffset, n, rightOffset, 0));
            return blocks;
        }

        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = string.Equals(left[i], right[j], StringComparison.Ordinal)
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var li = 0;
        var ri = 0;
        while (li < n || ri < m)
        {
            if (li < n && ri < m && string.Equals(left[li], right[ri], StringComparison.Ordinal))
            {
                var startLeft = li;
                var startRight = ri;
                while (li < n && ri < m && string.Equals(left[li], right[ri], StringComparison.Ordinal))
                {
                    li++;
                    ri++;
                }

                blocks.Add(new DiffBlock(BlockKind.Equal, leftOffset + startLeft, li - startLeft, rightOffset + startRight, ri - startRight));
                continue;
            }

            var changeLeft = li;
            var changeRight = ri;
            while (li < n || ri < m)
            {
                if (li < n && ri < m && string.Equals(left[li], right[ri], StringComparison.Ordinal))
                {
                    break;
                }

                if (li < n && (ri == m || lcs[li + 1, ri] >= lcs[li, ri + 1]))
                {
                    li++;
                }
                else
                {
                    ri++;
                }
            }

            blocks.Add(new DiffBlock(BlockKind.Change, leftOffset + changeLeft, li - changeLeft, rightOffset + changeRight, ri - changeRight));
        }

        return blocks;
    }

    /// <summary>相邻同类块合并（公共前后缀与中间段首尾同块时并成一块）。</summary>
    private static void AddBlock(List<DiffBlock> blocks, DiffBlock block)
    {
        if (block.LeftCount == 0 && block.RightCount == 0)
        {
            return;
        }

        if (blocks.Count > 0)
        {
            var last = blocks[^1];
            if (last.Kind == block.Kind &&
                last.LeftStart + last.LeftCount == block.LeftStart &&
                last.RightStart + last.RightCount == block.RightStart)
            {
                blocks[^1] = last with
                {
                    LeftCount = last.LeftCount + block.LeftCount,
                    RightCount = last.RightCount + block.RightCount,
                };
                return;
            }
        }

        blocks.Add(block);
    }
}
