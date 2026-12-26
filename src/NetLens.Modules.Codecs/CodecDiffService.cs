namespace NetLens.Modules.Codecs;

/// <summary>字节差异区间（左侧与右侧在 <see cref="Offset"/> 起的差异块）。</summary>
public sealed record ByteDiffSpan(int Offset, int LeftLength, int RightLength);

/// <summary>字节级比对结果（相同前缀 / 后缀之外的差异块与相似度）。</summary>
public sealed record CodecDiffResult(IReadOnlyList<ByteDiffSpan> Spans, double Similarity, int LeftLength, int RightLength);

/// <summary>
/// 字节级 Diff（M09 · DiffService）：按公共前缀 / 后缀裁剪差异区，再按逐字节不等切块；
/// 纯函数、不修改输入，适用于载荷比对与回抓验证。
/// </summary>
public static class CodecDiffService
{
    /// <summary>比较两侧字节。</summary>
    public static CodecDiffResult Compare(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        var leftLength = left.Length;
        var rightLength = right.Length;
        if (leftLength == 0 && rightLength == 0)
        {
            return new CodecDiffResult([], 1.0, 0, 0);
        }

        var prefix = 0;
        var min = Math.Min(leftLength, rightLength);
        while (prefix < min && left[prefix] == right[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < min - prefix && left[leftLength - 1 - suffix] == right[rightLength - 1 - suffix])
        {
            suffix++;
        }

        var spans = new List<ByteDiffSpan>();
        if (prefix == leftLength && prefix == rightLength)
        {
            return new CodecDiffResult(spans, 1.0, leftLength, rightLength);
        }

        if (prefix == leftLength || prefix == rightLength)
        {
            // 一侧是另一侧的前缀：单一插入 / 删除块。
            spans.Add(new ByteDiffSpan(prefix, leftLength - prefix - suffix, rightLength - prefix - suffix));
        }
        else
        {
            var l = prefix;
            var r = prefix;
            var leftEnd = leftLength - suffix;
            var rightEnd = rightLength - suffix;
            while (l < leftEnd || r < rightEnd)
            {
                if (l < leftEnd && r < rightEnd && left[l] == right[r])
                {
                    l++;
                    r++;
                    continue;
                }

                var startL = l;
                var startR = r;
                // 直到后续字节重新对齐（最多向前看 64 字节）或耗尽。
                var aligned = false;
                for (var look = 1; look <= 64 && (l + look <= leftEnd || r + look <= rightEnd); look++)
                {
                    if (l + look <= leftEnd && r + look <= rightEnd && left[l + look] == right[r + look])
                    {
                        l += look;
                        r += look;
                        aligned = true;
                        break;
                    }
                }

                if (!aligned)
                {
                    l = leftEnd;
                    r = rightEnd;
                }

                spans.Add(new ByteDiffSpan(startL, l - startL, r - startR));
            }
        }

        var sameBytes = leftLength - spans.Sum(span => span.LeftLength);
        var max = Math.Max(leftLength, rightLength);
        var similarity = max == 0 ? 1.0 : Math.Round((double)sameBytes / max, 4);
        return new CodecDiffResult(spans, similarity, leftLength, rightLength);
    }

    /// <summary>便捷入口：比较两个字节数组。</summary>
    public static CodecDiffResult Compare(byte[] left, byte[] right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return Compare(left.AsSpan(), right.AsSpan());
    }
}
