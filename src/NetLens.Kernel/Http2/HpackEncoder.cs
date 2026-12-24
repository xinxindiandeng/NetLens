namespace NetLens.Kernel.Http2;

using System.Text;

/// <summary>
/// HPACK 编码器（RFC 7541）：静态表精确匹配用索引表示，名称命中用「无索引字面量 + 索引名」，
/// 其余用「无索引字面量 + 新名」。无状态（不写动态表、不启用 Huffman），任意标准解码器均可解。
/// </summary>
public static class HpackEncoder
{
    /// <summary>编码头部列表为 HPACK 头部块。</summary>
    /// <param name="headers">头部列表（名称须为 HTTP/2 小写；伪头须位于普通头之前，由调用方保证顺序）。</param>
    public static byte[] Encode(IReadOnlyList<(string Name, string Value)> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var output = new List<byte>(64);
        foreach (var (name, value) in headers)
        {
            var full = HpackStaticTable.Find(name, value);
            if (full > 0)
            {
                WriteInt(output, 0x80, 7, full);
                continue;
            }

            var nameIndex = HpackStaticTable.FindName(name);
            if (nameIndex > 0)
            {
                WriteInt(output, 0x00, 4, nameIndex);
            }
            else
            {
                output.Add(0x00);
                WriteString(output, name);
            }

            WriteString(output, value);
        }

        return [.. output];
    }

    private static void WriteInt(List<byte> output, byte prefix, int prefixBits, int value)
    {
        var mask = (1 << prefixBits) - 1;
        if (value < mask)
        {
            output.Add((byte)(prefix | value));
            return;
        }

        output.Add((byte)(prefix | mask));
        value -= mask;
        while (value >= 128)
        {
            output.Add((byte)((value & 0x7f) | 0x80));
            value >>= 7;
        }

        output.Add((byte)value);
    }

    private static void WriteString(List<byte> output, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteInt(output, 0x00, 7, bytes.Length);
        output.AddRange(bytes);
    }
}
