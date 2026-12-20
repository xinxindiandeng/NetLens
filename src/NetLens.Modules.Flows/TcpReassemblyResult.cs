namespace NetLens.Modules.Flows;

/// <summary>单次 TCP 重组结果。</summary>
public sealed record TcpReassemblyResult(
    IReadOnlyList<ReadOnlyMemory<byte>> NewData,
    bool OutOfOrder,
    bool IsRetransmission,
    bool GapDetected,
    long? GapStart,
    long? GapEnd)
{
    /// <summary>空结果（无新数据、无异常）。</summary>
    public static TcpReassemblyResult Empty { get; } = new(Array.Empty<ReadOnlyMemory<byte>>(), false, false, false, null, null);

    /// <summary>本次新增的连续字节数。</summary>
    public int NewBytes
    {
        get
        {
            var total = 0;
            for (var i = 0; i < NewData.Count; i++)
            {
                total += NewData[i].Length;
            }

            return total;
        }
    }
}
