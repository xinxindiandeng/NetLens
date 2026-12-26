namespace NetLens.Modules.Tunnel;

using System.Buffers.Binary;
using NetLens.Kernel.Models;

/// <summary>
/// 隧道帧编解码（M10）：<c>[Type:u8][Flags:u8][Len:u32 大端][Payload]</c>；单帧上限可配置（默认 1 MB）。
/// 帧格式与 <c>netlens-tunnel/1</c> 版本一致；未知类型按原样保留（由上层决定忽略或报错）。
/// </summary>
public sealed class TunnelFrameCodec
{
    /// <summary>协议版本标识。</summary>
    public const string ProtocolVersion = "netlens-tunnel/1";

    /// <summary>帧头长度（Type 1 + Flags 1 + Len 4）。</summary>
    public const int HeaderLength = 6;

    /// <summary>编码 / 解码字节序（网络序大端）。</summary>
    public int MaxFrameSize { get; }

    /// <summary>构造帧编解码器。</summary>
    /// <param name="maxFrameSize">单帧载荷上限（默认 1 MB；最小 1）。</param>
    public TunnelFrameCodec(int maxFrameSize = 1024 * 1024)
    {
        MaxFrameSize = Math.Max(1, maxFrameSize);
    }

    /// <summary>编码为帧字节。</summary>
    /// <exception cref="ArgumentException">载荷超过上限。</exception>
    public byte[] Encode(TunnelMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var payload = message.Payload ?? [];
        if (payload.Length > MaxFrameSize)
        {
            throw new ArgumentException($"隧道帧载荷 {payload.Length} 字节超过上限 {MaxFrameSize}。", nameof(message));
        }

        var frame = new byte[HeaderLength + payload.Length];
        frame[0] = (byte)message.Type;
        frame[1] = message.Flags;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(2, 4), (uint)payload.Length);
        payload.CopyTo(frame, HeaderLength);
        return frame;
    }

    /// <summary>解码帧字节。</summary>
    /// <exception cref="FormatException">长度不足 / 长度字段超出限制 / 长度与负载不一致。</exception>
    public TunnelMessage Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < HeaderLength)
        {
            throw new FormatException($"隧道帧长度 {frame.Length} 小于帧头 {HeaderLength} 字节。");
        }

        var type = (TunnelMessageType)frame[0];
        var flags = frame[1];
        var length = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(2, 4));
        if (length > (uint)MaxFrameSize)
        {
            throw new FormatException($"隧道帧声明载荷 {length} 字节超过上限 {MaxFrameSize}。");
        }

        if (frame.Length != HeaderLength + length)
        {
            throw new FormatException($"隧道帧长度不一致：声明 {length} 字节，实际 {frame.Length - HeaderLength} 字节。");
        }

        return new TunnelMessage(type, frame[HeaderLength..].ToArray(), flags);
    }

    /// <summary>从流中读取完整帧是否成功（用于测试与流式解包）。</summary>
    public static bool TryGetFrameLength(ReadOnlySpan<byte> header, out int totalLength, out string? error)
    {
        totalLength = 0;
        error = null;
        if (header.Length < HeaderLength)
        {
            error = "帧头不足。";
            return false;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(2, 4));
        if (length > int.MaxValue - HeaderLength)
        {
            error = "帧长度溢出。";
            return false;
        }

        totalLength = HeaderLength + (int)length;
        return true;
    }
}
