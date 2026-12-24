namespace NetLens.Kernel.Http2;

using System.Text;

/// <summary>HPACK Huffman 解码（RFC 7541 §5.2）：按位累积码字查表，末尾不足 8 位必须是全 1 填充。</summary>
internal static class HpackHuffman
{
    private static readonly Dictionary<(int Code, int Bits), int> Lookup = BuildLookup();

    /// <summary>解码 Huffman 字节串。</summary>
    /// <param name="data">Huffman 编码字节。</param>
    public static byte[] Decode(ReadOnlySpan<byte> data)
    {
        var output = new List<byte>(data.Length + 8);
        var code = 0;
        var bits = 0;
        foreach (var value in data)
        {
            for (var shift = 7; shift >= 0; shift--)
            {
                code = (code << 1) | ((value >> shift) & 1);
                bits++;
                if (Lookup.TryGetValue((code, bits), out var symbol))
                {
                    if (symbol == 256)
                    {
                        // EOS 出现在串中视为编码错误，实际数据到此为止。
                        return [.. output];
                    }

                    output.Add((byte)symbol);
                    code = 0;
                    bits = 0;
                }
                else if (bits > 30)
                {
                    throw new FormatException("HPACK Huffman 码字超过 30 位。");
                }
            }
        }

        if (bits >= 8 || (bits > 0 && code != (1 << bits) - 1))
        {
            throw new FormatException("HPACK Huffman 填充不是全 1。");
        }

        return [.. output];
    }

    /// <summary>解码 Huffman 字节串为字符串（UTF-8）。</summary>
    /// <param name="data">Huffman 编码字节。</param>
    public static string DecodeString(ReadOnlySpan<byte> data) => Encoding.UTF8.GetString(Decode(data));

    private static Dictionary<(int Code, int Bits), int> BuildLookup()
    {
        var codes = HpackHuffmanTable.Codes;
        var lengths = HpackHuffmanTable.Lengths;
        var lookup = new Dictionary<(int, int), int>(codes.Length);
        for (var symbol = 0; symbol < codes.Length; symbol++)
        {
            lookup[(codes[symbol], lengths[symbol])] = symbol;
        }

        return lookup;
    }
}
