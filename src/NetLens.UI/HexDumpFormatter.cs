namespace NetLens.UI;

using System.Globalization;
using System.Text;

/// <summary>字节 Hex 转储格式化（纯函数）：每行 16 字节，偏移 + 两组十六进制 + ASCII 预览。</summary>
internal static class HexDumpFormatter
{
    /// <summary>字节查看器单次展示的最大字节数（避免大包拖慢界面）。</summary>
    public const int MaxBytes = 4096;

    private const int BytesPerLine = 16;

    /// <summary>把以空白分隔的十六进制字节串（如 <c>45 00 3C</c>）格式化为 Hex 转储文本；非法片段处停止。</summary>
    /// <param name="hex">十六进制字节串（也支持无分隔的偶数长度串）。</param>
    public static string Format(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return string.Empty;
        }

        var bytes = Parse(hex);
        return bytes.Count == 0 ? string.Empty : Format(bytes.ToArray());
    }

    /// <summary>把字节序列格式化为 Hex 转储文本（空序列返回空串）。</summary>
    /// <param name="bytes">原始字节。</param>
    public static string Format(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(bytes.Length * 4 + ((bytes.Length / BytesPerLine) + 1) * 12);
        for (var offset = 0; offset < bytes.Length; offset += BytesPerLine)
        {
            if (offset > 0)
            {
                builder.Append('\n');
            }

            var count = Math.Min(BytesPerLine, bytes.Length - offset);
            builder.Append(offset.ToString("x8", CultureInfo.InvariantCulture)).Append("  ");
            for (var i = 0; i < BytesPerLine; i++)
            {
                if (i == 8)
                {
                    builder.Append(' ');
                }

                if (i < count)
                {
                    builder.Append(bytes[offset + i].ToString("x2", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append("  ");
                }

                builder.Append(' ');
            }

            builder.Append(" |");
            for (var i = 0; i < count; i++)
            {
                var value = bytes[offset + i];
                builder.Append(value is >= 0x20 and <= 0x7E ? (char)value : '.');
            }

            builder.Append('|');
        }

        return builder.ToString();
    }

    private static List<byte> Parse(string hex)
    {
        var list = new List<byte>(hex.Length / 3 + 1);
        var span = hex.AsSpan();
        var index = 0;
        while (index < span.Length)
        {
            while (index < span.Length && char.IsWhiteSpace(span[index]))
            {
                index++;
            }

            if (index >= span.Length)
            {
                break;
            }

            var start = index;
            while (index < span.Length && !char.IsWhiteSpace(span[index]))
            {
                index++;
            }

            var token = span[start..index];
            if (token.Length % 2 != 0)
            {
                break;
            }

            var valid = true;
            for (var i = 0; i < token.Length; i += 2)
            {
                if (!byte.TryParse(token.Slice(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                {
                    valid = false;
                    break;
                }

                list.Add(value);
            }

            if (!valid)
            {
                break;
            }
        }

        return list;
    }
}
