namespace NetLens.Services.Codec;

/// <summary>差异块分页结果。</summary>
/// <param name="Blocks">当前页差异块。</param>
/// <param name="PageIndex">实际页号（0 起，越界自动夹取）。</param>
/// <param name="PageCount">总页数（空结果固定 1 页）。</param>
/// <param name="TotalBlocks">差异块总数。</param>
public sealed record DiffPage(IReadOnlyList<LineDiff.DiffBlock> Blocks, int PageIndex, int PageCount, int TotalBlocks);

/// <summary>
/// 封包比对服务（UI 规范 §26.5）：封装按行差异计算与差异块分页（纯函数、无状态）。
/// </summary>
public static class PacketCompareService
{
    /// <summary>差异块默认分页大小。</summary>
    public const int DefaultPageSize = 20;

    /// <summary>按行 LCS 比对两侧文本。</summary>
    /// <param name="left">左侧文本。</param>
    /// <param name="right">右侧文本。</param>
    public static LineDiff.DiffResult Compare(string? left, string? right) => LineDiff.Compare(left, right);

    /// <summary>按页切分差异块（页号从 0 起，越界自动夹取）。</summary>
    /// <param name="result">比对结果。</param>
    /// <param name="pageIndex">请求页号。</param>
    /// <param name="pageSize">每页块数（必须为正整数）。</param>
    public static DiffPage Page(LineDiff.DiffResult result, int pageIndex, int pageSize = DefaultPageSize)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), "每页条数必须为正整数。");
        }

        var total = result.Blocks.Count;
        var pageCount = total == 0 ? 1 : (total + pageSize - 1) / pageSize;
        var index = Math.Clamp(pageIndex, 0, pageCount - 1);
        var blocks = total == 0
            ? Array.Empty<LineDiff.DiffBlock>()
            : result.Blocks.Skip(index * pageSize).Take(pageSize).ToArray();
        return new DiffPage(blocks, index, pageCount, total);
    }
}
