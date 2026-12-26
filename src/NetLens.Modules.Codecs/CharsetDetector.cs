namespace NetLens.Modules.Codecs;

using System.Text;

/// <summary>字符集检测结果。</summary>
/// <param name="EncodingName">检测到的编码名（UTF-8 / UTF-16LE / UTF-16BE / ASCII / Latin1）。</param>
/// <param name="HasBom">是否存在 BOM。</param>
/// <param name="Confidence">置信度 0–1。</param>
public sealed record DetectedCharset(string EncodingName, bool HasBom, double Confidence);

/// <summary>
/// 字符集检测（M09）：按 BOM → 严格 UTF-8 校验 → ASCII → UTF-16 启发 → Latin1 回退；
/// 纯 BCL，不依赖代码页包（GBK / Shift-JIS 等多字节代码页需调用方显式指定）。
/// </summary>
public static class CharsetDetector
{
    /// <summary>检测字节序列的字符集。</summary>
    /// <param name="bytes">待检测字节（仅使用前 8192 字节采样，不修改输入）。</param>
    public static DetectedCharset Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new DetectedCharset("UTF-8", true, 1.0);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return new DetectedCharset("UTF-16LE", true, 1.0);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return new DetectedCharset("UTF-16BE", true, 1.0);
        }

        if (bytes.Length == 0)
        {
            return new DetectedCharset("UTF-8", false, 0.5);
        }

        var sample = bytes[..Math.Min(bytes.Length, 8192)];
        if (IsValidUtf8(sample))
        {
            var allAscii = true;
            foreach (var b in sample)
            {
                if (b >= 0x80)
                {
                    allAscii = false;
                    break;
                }
            }

            return allAscii
                ? new DetectedCharset("ASCII", false, 0.9)
                : new DetectedCharset("UTF-8", false, 0.95);
        }

        if (LooksLikeUtf16(sample, littleEndian: true))
        {
            return new DetectedCharset("UTF-16LE", false, 0.7);
        }

        if (LooksLikeUtf16(sample, littleEndian: false))
        {
            return new DetectedCharset("UTF-16BE", false, 0.7);
        }

        return new DetectedCharset("Latin1", false, 0.4);
    }

    private static bool IsValidUtf8(ReadOnlySpan<byte> bytes)
    {
        var index = 0;
        while (index < bytes.Length)
        {
            var first = bytes[index];
            int extra;
            int min;
            if (first < 0x80)
            {
                index++;
                continue;
            }

            if (first is >= 0xC2 and <= 0xDF)
            {
                extra = 1;
                min = 0x80;
            }
            else if (first is >= 0xE0 and <= 0xEF)
            {
                extra = 2;
                min = 0x800;
            }
            else if (first is >= 0xF0 and <= 0xF4)
            {
                extra = 3;
                min = 0x10000;
            }
            else
            {
                return false;
            }

            if (index + extra >= bytes.Length)
            {
                return false;
            }

            var value = first & (0x7F >> extra);
            for (var i = 1; i <= extra; i++)
            {
                var next = bytes[index + i];
                if ((next & 0xC0) != 0x80)
                {
                    return false;
                }

                value = (value << 6) | (next & 0x3F);
            }

            if (value < min || value > 0x10FFFF || (value >= 0xD800 && value <= 0xDFFF))
            {
                return false;
            }

            index += extra + 1;
        }

        return true;
    }

    private static bool LooksLikeUtf16(ReadOnlySpan<byte> bytes, bool littleEndian)
    {
        if (bytes.Length < 4 || bytes.Length % 2 != 0)
        {
            return false;
        }

        var zeroHighBytes = 0;
        var printablePairs = 0;
        var pairs = bytes.Length / 2;
        for (var i = 0; i < pairs && i < 256; i++)
        {
            var low = bytes[i * 2];
            var high = bytes[i * 2 + 1];
            var code = littleEndian ? (high << 8) | low : (low << 8) | high;
            if (littleEndian ? high == 0 && low >= 0x20 : low == 0 && high >= 0x20)
            {
                zeroHighBytes++;
            }

            if (code is >= 0x20 and < 0xD800 or >= 0xE000 and < 0xFFFE)
            {
                printablePairs++;
            }
        }

        var compared = Math.Min(pairs, 256);
        return compared > 0 && printablePairs == compared && zeroHighBytes >= compared / 4;
    }

    /// <summary>按检测结果解码为文本（Latin1 回退不抛异常）。</summary>
    public static string DecodeToString(ReadOnlySpan<byte> bytes, out DetectedCharset detected)
    {
        detected = Detect(bytes);
        var encoding = detected.EncodingName switch
        {
            "UTF-16LE" => Encoding.Unicode,
            "UTF-16BE" => Encoding.BigEndianUnicode,
            "ASCII" or "UTF-8" => Encoding.UTF8,
            _ => Encoding.Latin1,
        };
        var skip = detected.HasBom ? (encoding == Encoding.UTF8 ? 3 : 2) : 0;
        return encoding.GetString(bytes[skip..]);
    }
}
