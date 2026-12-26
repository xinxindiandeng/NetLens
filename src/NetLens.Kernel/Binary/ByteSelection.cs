namespace NetLens.Kernel.Binary;

/// <summary>字节选区（§3.9）：相对来源起点的偏移与长度（<see cref="Length"/> ≥ 1）。</summary>
/// <param name="Offset">起始偏移（相对来源起点）。</param>
/// <param name="Length">字节数。</param>
public readonly record struct ByteSelection(int Offset, int Length)
{
    /// <summary>偏移是否落在选区内（左闭右开）。</summary>
    /// <param name="offset">要判断的字节偏移。</param>
    public bool Contains(int offset) => offset >= Offset && offset < Offset + Length;

    /// <summary>把任意 [start, end) 区间归一化并夹紧到 [0, totalLength)，保证结果长度 ≥ 1。</summary>
    /// <param name="start">起始偏移（可大于 end）。</param>
    /// <param name="end">结束偏移（不含）。</param>
    /// <param name="totalLength">来源总字节数。</param>
    public static ByteSelection Normalize(int start, int end, int totalLength)
    {
        if (totalLength <= 0)
        {
            return new ByteSelection(0, 1);
        }

        var a = Math.Min(start, end);
        var b = Math.Max(start, end);
        a = Math.Clamp(a, 0, totalLength - 1);
        b = Math.Clamp(b, a + 1, totalLength);
        return new ByteSelection(a, b - a);
    }
}
