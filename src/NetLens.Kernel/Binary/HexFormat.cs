namespace NetLens.Kernel.Binary;

using System.Text;

/// <summary>Hex 行格式化纯函数（主文档 §3.9 / §24.2 B9–B10），无状态、可单测。</summary>
public static class HexFormat
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private const char Placeholder = '·';

    /// <summary>
    /// 格式化为 Hex 字符串：每字节固定 2 位十六进制 + 1 个空格；分组处再加 1 个空格；末字节无尾随空格。
    /// </summary>
    public static string ToHex(ReadOnlySpan<byte> bytes, bool upperCase = false, int groupSize = 8, bool spaceBetweenBytes = true)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        var format = upperCase ? "X2" : "x2";
        var builder = new StringBuilder(bytes.Length * (spaceBetweenBytes ? 3 : 2) + 8);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                if (spaceBetweenBytes)
                {
                    builder.Append(' ');
                    if (groupSize > 0 && i % groupSize == 0)
                    {
                        builder.Append(' ');
                    }
                }
            }

            builder.Append(bytes[i].ToString(format));
        }

        return builder.ToString();
    }

    /// <summary>
    /// 把字节映射为文本列：不可打印/控制字符为 <c>·</c>；多字节字符占首字节列，续字节列为空格，保证列与字节一一对应。
    /// 严格 UTF-8 校验失败时回退 Latin-1（<paramref name="fallback"/> 为 true）。
    /// </summary>
    public static string ToText(ReadOnlySpan<byte> bytes, ByteTextEncoding encoding, out int printableCount, out bool fallback)
    {
        fallback = false;
        var effective = encoding;
        if (encoding == ByteTextEncoding.Auto)
        {
            effective = TryStrictUtf8(bytes) ? ByteTextEncoding.Utf8 : ByteTextEncoding.Latin1;
            fallback = effective == ByteTextEncoding.Latin1 && !IsPureAscii(bytes);
        }

        printableCount = 0;
        var cells = new char[bytes.Length];
        Array.Fill(cells, ' ');

        if (effective == ByteTextEncoding.Utf8)
        {
            FillUtf8(bytes, cells, ref printableCount);
        }
        else if (effective == ByteTextEncoding.Ascii)
        {
            FillSingleByte(bytes, cells, ref printableCount, static b => b);
        }
        else
        {
            FillSingleByte(bytes, cells, ref printableCount, static b => b);
        }

        return new string(cells);
    }

    /// <summary>格式化偏移列（默认 8 位十六进制；十进制时右对齐）。</summary>
    public static string FormatOffset(int offset, int offsetBase = 16, int minDigits = 8) =>
        offsetBase == 10
            ? offset.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(minDigits)
            : offset.ToString("x", System.Globalization.CultureInfo.InvariantCulture).PadLeft(minDigits, '0');

    /// <summary>生成三列表头；文本列头标明有效编码与回退。</summary>
    public static HexColumnHeaders ColumnHeaders(ByteTextEncoding requested, string? effectiveEncoding = null, bool fallback = false)
    {
        var effective = effectiveEncoding ?? requested switch
        {
            ByteTextEncoding.Ascii => "ASCII",
            ByteTextEncoding.Utf8 => "UTF-8",
            ByteTextEncoding.Latin1 => "Latin-1",
            _ => "ASCII/UTF-8",
        };
        var text = fallback ? $"文本（{effective} · 回退）" : $"文本（{effective}）";
        return new HexColumnHeaders("偏移", "Hex（每字节 2 位 + 空格）", text);
    }

    /// <summary>生成 C 数组字面量（每行 <paramref name="perLine"/> 字节）。</summary>
    public static string ToCArray(ReadOnlySpan<byte> bytes, int perLine = 12)
    {
        if (bytes.Length == 0)
        {
            return "const unsigned char data[] = { };";
        }

        var builder = new StringBuilder(bytes.Length * 6 + 32);
        builder.Append("const unsigned char data[] = {\n");
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i % perLine == 0)
            {
                builder.Append("    ");
            }

            builder.Append("0x").Append(bytes[i].ToString("x2"));
            if (i < bytes.Length - 1)
            {
                builder.Append(',');
                builder.Append((i + 1) % perLine == 0 ? "\n" : " ");
            }
        }

        builder.Append("\n};");
        return builder.ToString();
    }

    private static bool TryStrictUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static bool IsPureAscii(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if (b >= 0x80)
            {
                return false;
            }
        }

        return true;
    }

    private static void FillUtf8(ReadOnlySpan<byte> bytes, char[] cells, ref int printableCount)
    {
        var index = 0;
        while (index < bytes.Length)
        {
            var consumed = Utf8SequenceLength(bytes, index, out var valid);
            if (!valid)
            {
                cells[index] = Placeholder;
                index++;
                continue;
            }

            var length = Math.Min(consumed, bytes.Length - index);
            var text = StrictUtf8.GetString(bytes.Slice(index, length));
            if (text.Length == 1 && IsPrintable(text[0]))
            {
                cells[index] = text[0];
                printableCount++;
            }
            else if (text.Length == 1)
            {
                cells[index] = Placeholder;
            }
            else
            {
                cells[index] = text[0];
                printableCount++;
            }

            index += length;
        }
    }

    private static int Utf8SequenceLength(ReadOnlySpan<byte> bytes, int index, out bool valid)
    {
        var first = bytes[index];
        if (first < 0x80)
        {
            valid = true;
            return 1;
        }

        int length;
        if ((first & 0xE0) == 0xC0)
        {
            length = 2;
        }
        else if ((first & 0xF0) == 0xE0)
        {
            length = 3;
        }
        else if ((first & 0xF8) == 0xF0)
        {
            length = 4;
        }
        else
        {
            valid = false;
            return 1;
        }

        if (index + length > bytes.Length)
        {
            valid = false;
            return 1;
        }

        for (var i = 1; i < length; i++)
        {
            if ((bytes[index + i] & 0xC0) != 0x80)
            {
                valid = false;
                return 1;
            }
        }

        valid = true;
        return length;
    }

    private static void FillSingleByte(ReadOnlySpan<byte> bytes, char[] cells, ref int printableCount, Func<byte, int> map)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            var value = map(bytes[i]);
            if (IsPrintable((char)value))
            {
                cells[i] = (char)value;
                printableCount++;
            }
            else
            {
                cells[i] = Placeholder;
            }
        }
    }

    private static bool IsPrintable(char c) => c >= ' ' && c != '\u007F';
}
