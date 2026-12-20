namespace NetLens.Kernel.Primitives;

/// <summary>字节区间（偏移 + 长度）。</summary>
public readonly record struct ByteRange(int Offset, int Length)
{
    /// <summary>区间结束偏移（不含）。</summary>
    public int End => Offset + Length;

    /// <summary>是否非空。</summary>
    public bool IsEmpty => Length <= 0;

    /// <summary>两个区间是否有重叠。</summary>
    public bool Overlaps(ByteRange other) =>
        Length > 0 && other.Length > 0 && Offset < other.End && other.Offset < End;

    /// <summary>判断偏移是否落在区间内。</summary>
    public bool Contains(int offset) => offset >= Offset && offset < End;
}
