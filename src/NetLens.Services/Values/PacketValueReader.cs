namespace NetLens.Services.Values;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using NetLens.Services.Toolbox;

/// <summary>取值器支持的数据类型（UI 规范 §26.4.8「从封包取值」）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PacketValueKind>))]
public enum PacketValueKind
{
    /// <summary>整数（1 / 2 / 4 / 8 字节，大端）。</summary>
    Integer,

    /// <summary>浮点（4 / 8 字节 IEEE754，大端）。</summary>
    Float,

    /// <summary>字节数组（Hex）。</summary>
    ByteArray,

    /// <summary>字符串（UTF-8）。</summary>
    Text,
}

/// <summary>一次取值的结果：<see cref="Display"/> 供列表展示，<see cref="CopyText"/> 供「复制结果」。</summary>
/// <param name="Offset">起始偏移（字节）。</param>
/// <param name="Length">取值长度（字节）。</param>
/// <param name="Display">展示文本。</param>
/// <param name="CopyText">复制文本（数值 / 文本 / Hex 原文）。</param>
public sealed record PacketValueRead(int Offset, int Length, string Display, string CopyText);

/// <summary>
/// 取值器纯逻辑（UI 规范 §26.4.8）：按偏移 + 长度 + 类型从包字节取一个值。
/// 多字节数值按网络序（大端）解释；越界 / 长度不支持抛 <see cref="FormatException"/>，消息是中文原因（含可用范围）。
/// </summary>
public static class PacketValueReader
{
    private const int DisplayByteLimit = 32;

    /// <summary>类型中文名（界面芯片与列表共用）。</summary>
    /// <param name="kind">数据类型。</param>
    public static string KindLabel(PacketValueKind kind) => kind switch
    {
        PacketValueKind.Integer => "整数",
        PacketValueKind.Float => "浮点",
        PacketValueKind.ByteArray => "字节数组",
        _ => "字符串",
    };

    /// <summary>把封包 Hex 文本解析成字节（界面「取值」入口共用；非法 Hex 抛中文 <see cref="FormatException"/>）。</summary>
    /// <param name="hex">封包 Hex 文本（允许空格 / 冒号 / 0x 前缀）。</param>
    public static byte[] ParsePacket(string? hex)
    {
        try
        {
            return ProtocolToolbox.ParseHex(hex ?? string.Empty);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"没有可用字节：{ex.Message}", ex);
        }
    }

    /// <summary>从 Hex 文本取值（界面「从当前封包取值」入口；Hex 允许空格 / 冒号 / 0x 前缀）。</summary>
    /// <param name="hex">封包 Hex 文本。</param>
    /// <param name="offset">起始偏移（字节）。</param>
    /// <param name="length">取值长度（字节）。</param>
    /// <param name="kind">数据类型。</param>
    public static PacketValueRead ReadFromHex(string? hex, int offset, int length, PacketValueKind kind) =>
        Read(ParsePacket(hex), offset, length, kind);

    /// <summary>从字节取值；越界给出可用范围，长度不匹配给出支持的长度集合。</summary>
    /// <param name="bytes">封包字节。</param>
    /// <param name="offset">起始偏移（字节）。</param>
    /// <param name="length">取值长度（字节）。</param>
    /// <param name="kind">数据类型。</param>
    public static PacketValueRead Read(ReadOnlySpan<byte> bytes, int offset, int length, PacketValueKind kind)
    {
        if (length <= 0)
        {
            throw new FormatException("长度必须 ≥ 1 字节。");
        }

        if (offset < 0)
        {
            throw new FormatException($"偏移不能为负（当前 {offset.ToString(CultureInfo.InvariantCulture)}）。");
        }

        if (kind == PacketValueKind.Integer && length is not (1 or 2 or 4 or 8))
        {
            throw new FormatException($"整数只支持 1 / 2 / 4 / 8 字节（当前 {length.ToString(CultureInfo.InvariantCulture)}）。");
        }

        if (kind == PacketValueKind.Float && length is not (4 or 8))
        {
            throw new FormatException($"浮点只支持 4 / 8 字节（当前 {length.ToString(CultureInfo.InvariantCulture)}）。");
        }

        if (offset > bytes.Length - length)
        {
            throw new FormatException(
                $"越界：偏移 {offset.ToString(CultureInfo.InvariantCulture)} + 长度 {length.ToString(CultureInfo.InvariantCulture)} 超出包长 {(bytes.Length).ToString(CultureInfo.InvariantCulture)} 字节（可用范围 0–{Math.Max(0, bytes.Length - 1).ToString(CultureInfo.InvariantCulture)}）。");
        }

        var span = bytes.Slice(offset, length);
        return kind switch
        {
            PacketValueKind.Integer => Integer(span, offset, length),
            PacketValueKind.Float => Float(span, offset, length),
            PacketValueKind.ByteArray => ByteArray(span, offset, length),
            _ => Text(span, offset, length),
        };
    }

    private static PacketValueRead Integer(ReadOnlySpan<byte> span, int offset, int length)
    {
        var value = length switch
        {
            1 => span[0],
            2 => BinaryPrimitives.ReadUInt16BigEndian(span),
            4 => BinaryPrimitives.ReadUInt32BigEndian(span),
            _ => BinaryPrimitives.ReadUInt64BigEndian(span),
        };
        var text = value.ToString(CultureInfo.InvariantCulture);
        return new PacketValueRead(offset, length, $"{text} (0x{value:X})", text);
    }

    private static PacketValueRead Float(ReadOnlySpan<byte> span, int offset, int length)
    {
        var text = length == 4
            ? BinaryPrimitives.ReadSingleBigEndian(span).ToString("R", CultureInfo.InvariantCulture)
            : BinaryPrimitives.ReadDoubleBigEndian(span).ToString("R", CultureInfo.InvariantCulture);
        return new PacketValueRead(offset, length, text, text);
    }

    private static PacketValueRead ByteArray(ReadOnlySpan<byte> span, int offset, int length)
    {
        var hex = ProtocolToolbox.ToHex(span);
        var display = length > DisplayByteLimit
            ? $"{ProtocolToolbox.ToHex(span[..DisplayByteLimit])} …（共 {length.ToString(CultureInfo.InvariantCulture)} 字节）"
            : hex;
        return new PacketValueRead(offset, length, display, hex);
    }

    private static PacketValueRead Text(ReadOnlySpan<byte> span, int offset, int length)
    {
        var text = Encoding.UTF8.GetString(span);
        return new PacketValueRead(offset, length, text, text);
    }
}
