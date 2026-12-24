namespace NetLens.Modules.Proxy;

/// <summary>HTTP/2 帧序列化（9 字节帧头 + 载荷），供写侧重分帧使用。</summary>
internal static class Http2FrameWriter
{
    /// <summary>24 位帧长度上限（RFC 7540 §4.2）。</summary>
    public const int MaxPayloadLength = 0xFFFFFF;

    /// <summary>31 位流 ID 上限。</summary>
    public const int MaxStreamId = 0x7FFFFFFF;

    /// <summary>追加一帧到输出缓冲。</summary>
    /// <param name="output">输出缓冲。</param>
    /// <param name="type">帧类型。</param>
    /// <param name="flags">帧标志。</param>
    /// <param name="streamId">31 位流 ID（0 为连接级帧）。</param>
    /// <param name="payload">载荷（长度不超过 24 位上限）。</param>
    public static void Append(List<byte> output, byte type, byte flags, int streamId, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (payload.Length > MaxPayloadLength)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), payload.Length, $"HTTP/2 帧载荷超过 24 位长度上限（{MaxPayloadLength}）。");
        }

        if (streamId < 0 || streamId > MaxStreamId)
        {
            throw new ArgumentOutOfRangeException(nameof(streamId), streamId, $"HTTP/2 流 ID 越界（0..{MaxStreamId}）。");
        }

        output.Add((byte)(payload.Length >> 16));
        output.Add((byte)(payload.Length >> 8));
        output.Add((byte)payload.Length);
        output.Add(type);
        output.Add(flags);
        output.Add((byte)((streamId >> 24) & 0x7f));
        output.Add((byte)(streamId >> 16));
        output.Add((byte)(streamId >> 8));
        output.Add((byte)streamId);
        output.AddRange(payload);
    }
}
