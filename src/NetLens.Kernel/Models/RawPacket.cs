namespace NetLens.Kernel.Models;

/// <summary>抓包源输出的原始帧/包（不可变）。</summary>
public readonly record struct RawPacket(
    ReadOnlyMemory<byte> Data,
    int LinkType = 1,
    int InterfaceId = 0,
    DateTimeOffset Timestamp = default,
    int OriginalLength = 0,
    PacketDirection Direction = PacketDirection.Unknown,
    CaptureSourceKind SourceKind = CaptureSourceKind.File,
    long SourceSequence = 0,
    int SourceIndex = 0,
    bool IsLateArrival = false,
    int? OwnerPidHint = null,
    AppAttributionSource? OwnerSourceHint = null,
    AttributionConfidence? OwnerConfidenceHint = null,
    PacketOwnership? Ownership = null)
{
    /// <summary>实际捕获到的字节数。</summary>
    public int CapturedLength => Data.Length;

    /// <summary>线上原始长度；未提供时等于捕获长度。</summary>
    public int EffectiveOriginalLength => OriginalLength > 0 ? OriginalLength : Data.Length;
}
