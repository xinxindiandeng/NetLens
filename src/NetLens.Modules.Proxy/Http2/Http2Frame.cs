namespace NetLens.Modules.Proxy;

/// <summary>HTTP/2 帧头读取与帧类型/标志/设置项常量（RFC 7540 §4.1、§6）。</summary>
internal static class Http2Frame
{
    /// <summary>固定帧头长度（24 位长度 + 8 位类型 + 8 位标志 + 1 位保留 + 31 位流 ID）。</summary>
    public const int HeaderLength = 9;

    /// <summary>客户端连接前言长度。</summary>
    public const int PrefaceLength = 24;

    /// <summary>客户端连接前言。</summary>
    public static ReadOnlySpan<byte> Preface => "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8;

    public const byte TypeData = 0x0;
    public const byte TypeHeaders = 0x1;
    public const byte TypePriority = 0x2;
    public const byte TypeRstStream = 0x3;
    public const byte TypeSettings = 0x4;
    public const byte TypePushPromise = 0x5;
    public const byte TypePing = 0x6;
    public const byte TypeGoAway = 0x7;
    public const byte TypeWindowUpdate = 0x8;
    public const byte TypeContinuation = 0x9;

    public const byte FlagEndStream = 0x1;
    public const byte FlagAck = 0x1;
    public const byte FlagEndHeaders = 0x4;
    public const byte FlagPadded = 0x8;
    public const byte FlagPriority = 0x20;

    public const ushort SettingInitialWindowSize = 0x4;
    public const ushort SettingMaxFrameSize = 0x5;

    /// <summary>读取 9 字节帧头；缓冲不足返回 <c>false</c>。</summary>
    /// <param name="buffer">待解析字节（至少 9 字节）。</param>
    /// <param name="length">24 位载荷长度。</param>
    /// <param name="type">帧类型。</param>
    /// <param name="flags">帧标志。</param>
    /// <param name="streamId">31 位流 ID（已屏蔽保留位）。</param>
    public static bool TryReadHeader(ReadOnlySpan<byte> buffer, out int length, out byte type, out byte flags, out int streamId)
    {
        length = 0;
        type = 0;
        flags = 0;
        streamId = 0;
        if (buffer.Length < HeaderLength)
        {
            return false;
        }

        length = (buffer[0] << 16) | (buffer[1] << 8) | buffer[2];
        type = buffer[3];
        flags = buffer[4];
        streamId = ((buffer[5] & 0x7f) << 24) | (buffer[6] << 16) | (buffer[7] << 8) | buffer[8];
        return true;
    }

    /// <summary>读取 4 字节大端无符号整数（流 ID / 错误码 / 窗口增量）。</summary>
    /// <param name="data">至少 4 字节的切片。</param>
    public static uint ReadUInt32(ReadOnlySpan<byte> data) =>
        ((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | data[3];
}
