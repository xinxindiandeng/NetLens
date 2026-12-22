namespace NetLens.Services.Toolbox;

using System.Globalization;
using System.Text;

/// <summary>解码器定义（内置可逆编解码；插件解码器待 PluginFormatHub 接入）。</summary>
/// <param name="Id">稳定标识。</param>
/// <param name="Name">展示名称。</param>
/// <param name="Description">说明（编解码语义）。</param>
/// <param name="CanEncode">是否支持编码方向（文本 → 编码形式）。</param>
/// <param name="CanDecode">是否支持解码方向（编码形式 → 文本）。</param>
public sealed record DecoderDefinition(string Id, string Name, string Description, bool CanEncode, bool CanDecode);

/// <summary>
/// 解码器目录（UI 规范 §26.4.12）：当前内置 7 个可逆编解码器（本地纯计算，不联网、不执行脚本）；
/// 插件解码器（XOR / AES / Protobuf / MessagePack 等）需 PluginFormatHub，当前版本不接入。
/// </summary>
public static class DecoderCatalog
{
    /// <summary>全部内置解码器（顺序即界面展示顺序）。</summary>
    public static IReadOnlyList<DecoderDefinition> All { get; } =
    [
        new("base64", "Base64", "UTF-8 文本 ↔ Base64（标准字母表，解码容忍空白与缺失填充）", true, true),
        new("base64url", "Base64URL", "UTF-8 文本 ↔ URL 安全 Base64（- _ 无填充）", true, true),
        new("hex", "Hex", "UTF-8 文本 ↔ 十六进制字节（空格分隔）", true, true),
        new("url", "URL 百分号", "文本 ↔ 百分号编码（UTF-8，空格编码为 %20）", true, true),
        new("unicode", "Unicode 转义", "文本 ↔ \\uXXXX 转义（非 ASCII 与反斜杠转义）", true, true),
        new("html", "HTML 实体", "文本 ↔ HTML 实体（& < > \" ' 与数字字符引用）", true, true),
        new("rot13", "ROT13", "字母位移 13（编码与解码相同，仅作用于 A–Z / a–z）", true, true),
    ];

    /// <summary>按标识查找解码器；未找到返回 <c>null</c>。</summary>
    /// <param name="id">解码器标识。</param>
    public static DecoderDefinition? Find(string id) =>
        string.IsNullOrWhiteSpace(id) ? null : All.FirstOrDefault(decoder => string.Equals(decoder.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 解码器测试台（UI 规范 §26.4.12）：对内置解码器执行单次解码 / 编码；失败抛 <see cref="FormatException"/>，
/// 消息含中文原因与出错位置，不回显输入内容到日志。
/// </summary>
public static class DecoderTestBench
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>执行解码（编码形式 → 文本）。</summary>
    /// <param name="decoderId">解码器标识。</param>
    /// <param name="input">输入内容。</param>
    public static string Decode(string decoderId, string input)
    {
        var decoder = Resolve(decoderId);
        if (!decoder.CanDecode)
        {
            throw new FormatException($"解码器「{decoder.Name}」不支持解码方向。");
        }

        var text = RequireInput(input);
        return decoder.Id switch
        {
            "base64" => BytesToText(DecodeBase64(text, urlSafe: false)),
            "base64url" => BytesToText(DecodeBase64(text, urlSafe: true)),
            "hex" => BytesToText(DecodeHex(text)),
            "url" => DecodeUrl(text),
            "unicode" => DecodeUnicode(text),
            "html" => DecodeHtml(text),
            _ => Rot13(text),
        };
    }

    /// <summary>执行编码（文本 → 编码形式）。</summary>
    /// <param name="decoderId">解码器标识。</param>
    /// <param name="input">输入内容。</param>
    public static string Encode(string decoderId, string input)
    {
        var decoder = Resolve(decoderId);
        if (!decoder.CanEncode)
        {
            throw new FormatException($"解码器「{decoder.Name}」不支持编码方向。");
        }

        var text = RequireInput(input);
        return decoder.Id switch
        {
            "base64" => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
            "base64url" => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            "hex" => ProtocolToolbox.ToHex(Encoding.UTF8.GetBytes(text)),
            "url" => EncodeUrl(text),
            "unicode" => EncodeUnicode(text),
            "html" => EncodeHtml(text),
            _ => Rot13(text),
        };
    }

    private static DecoderDefinition Resolve(string decoderId)
    {
        var decoder = DecoderCatalog.Find(decoderId)
            ?? throw new FormatException($"未知解码器：{decoderId}。");
        return decoder;
    }

    private static string RequireInput(string input) =>
        string.IsNullOrEmpty(input) ? throw new FormatException("请先输入要处理的内容。") : input;

    private static byte[] DecodeBase64(string text, bool urlSafe)
    {
        var builder = new StringBuilder(text.Length + 3);
        var padding = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            if (c == '=')
            {
                padding++;
                for (var j = i + 1; j < text.Length; j++)
                {
                    if (text[j] != '=' && !char.IsWhiteSpace(text[j]))
                    {
                        throw new FormatException($"第 {i + 1} 个字符：'=' 只能出现在末尾。");
                    }
                }

                builder.Append('=');
                continue;
            }

            if (padding > 0)
            {
                throw new FormatException($"第 {i + 1} 个字符：填充符 '=' 之后不能再出现数据字符。");
            }

            if (urlSafe)
            {
                if (c is '-')
                {
                    builder.Append('+');
                }
                else if (c is '_')
                {
                    builder.Append('/');
                }
                else if (char.IsAsciiLetterOrDigit(c))
                {
                    builder.Append(c);
                }
                else
                {
                    throw new FormatException($"第 {i + 1} 个字符：'{c}' 不是 Base64URL 合法字符。");
                }
            }
            else
            {
                if (char.IsAsciiLetterOrDigit(c) || c is '+' or '/')
                {
                    builder.Append(c);
                }
                else
                {
                    throw new FormatException($"第 {i + 1} 个字符：'{c}' 不是 Base64 合法字符。");
                }
            }
        }

        var normalized = builder.ToString();
        if (normalized.Length == 0)
        {
            throw new FormatException("请先输入要解码的 Base64 内容。");
        }

        if (normalized.Length % 4 == 1)
        {
            throw new FormatException($"Base64 长度 {normalized.Length.ToString(CultureInfo.InvariantCulture)} 不合法（除以 4 余 1）。");
        }

        if (normalized.Length % 4 != 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - (normalized.Length % 4)), '=');
        }

        try
        {
            return Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            throw new FormatException("Base64 解码失败：字符或填充不合法。");
        }
    }

    private static byte[] DecodeHex(string text)
    {
        var digits = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c) || c is ':')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                throw new FormatException($"第 {i + 1} 个字符：'{c}' 不是十六进制字符。");
            }

            digits.Append(c);
        }

        if (digits.Length == 0)
        {
            throw new FormatException("请先输入要解码的十六进制内容。");
        }

        if (digits.Length % 2 != 0)
        {
            throw new FormatException($"十六进制长度必须是偶数（2 位 1 字节），当前 {digits.Length.ToString(CultureInfo.InvariantCulture)} 位。");
        }

        return Convert.FromHexString(digits.ToString());
    }

    private static string DecodeUrl(string text)
    {
        var bytes = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '%')
            {
                if (i + 2 >= text.Length)
                {
                    throw new FormatException($"第 {i + 1} 个字符：'%' 后需要两位十六进制。");
                }

                var hex = text.Substring(i + 1, 2);
                if (!Uri.IsHexDigit(hex[0]) || !Uri.IsHexDigit(hex[1]))
                {
                    throw new FormatException($"第 {i + 1} 个字符：'%' 后不是合法十六进制（{hex}）。");
                }

                bytes.Add(byte.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 2;
                continue;
            }

            if (c <= 0x7f)
            {
                bytes.Add((byte)c);
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes([c]));
            }
        }

        return BytesToText([.. bytes]);
    }

    private static string EncodeUrl(string text)
    {
        try
        {
            return Uri.EscapeDataString(text);
        }
        catch (UriFormatException ex)
        {
            throw new FormatException($"URL 编码失败：{ex.Message}");
        }
    }

    private static string DecodeUnicode(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c != '\\')
            {
                builder.Append(c);
                continue;
            }

            if (i + 1 >= text.Length)
            {
                throw new FormatException($"第 {i + 1} 个字符：反斜杠位于末尾，转义不完整。");
            }

            var next = text[i + 1];
            if (next == '\\')
            {
                builder.Append('\\');
                i++;
                continue;
            }

            if (next is not 'u')
            {
                builder.Append(c);
                continue;
            }

            if (i + 5 >= text.Length)
            {
                throw new FormatException($"第 {i + 1} 个字符：\\u 后需要 4 位十六进制。");
            }

            var hex = text.Substring(i + 2, 4);
            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            {
                throw new FormatException($"第 {i + 1} 个字符：\\u 后的 {hex} 不是 4 位十六进制。");
            }

            builder.Append((char)value);
            i += 5;
        }

        return builder.ToString();
    }

    private static string EncodeUnicode(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c == '\\')
            {
                builder.Append("\\\\");
            }
            else if (c is >= ' ' and <= '~')
            {
                builder.Append(c);
            }
            else
            {
                builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    private static string DecodeHtml(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c != '&')
            {
                builder.Append(c);
                continue;
            }

            var end = text.IndexOf(';', i + 1);
            if (end < 0 || end - i > 12)
            {
                builder.Append(c);
                continue;
            }

            var entity = text.Substring(i + 1, end - i - 1);
            if (!TryDecodeEntity(entity, out var decoded, out var invalid))
            {
                if (invalid)
                {
                    throw new FormatException($"第 {i + 1} 个字符：无效的 HTML 字符引用（&{entity};）。");
                }

                builder.Append(c);
                continue;
            }

            builder.Append(decoded);
            i = end;
        }

        return builder.ToString();
    }

    private static bool TryDecodeEntity(string entity, out string decoded, out bool invalid)
    {
        invalid = false;
        decoded = string.Empty;
        switch (entity)
        {
            case "amp":
                decoded = "&";
                return true;
            case "lt":
                decoded = "<";
                return true;
            case "gt":
                decoded = ">";
                return true;
            case "quot":
                decoded = "\"";
                return true;
            case "apos":
                decoded = "'";
                return true;
            case "nbsp":
                decoded = "\u00A0";
                return true;
        }

        if (entity.Length >= 2 && entity[0] == '#')
        {
            int codePoint;
            var isHex = entity[1] is 'x' or 'X';
            var digits = isHex ? entity[2..] : entity[1..];
            if (digits.Length == 0)
            {
                invalid = true;
                return false;
            }

            var ok = isHex
                ? int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out codePoint)
                : int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out codePoint);
            if (!ok || codePoint <= 0 || codePoint > 0x10FFFF || codePoint is >= 0xD800 and <= 0xDFFF)
            {
                invalid = true;
                return false;
            }

            decoded = char.ConvertFromUtf32(codePoint);
            return true;
        }

        return false;
    }

    private static string EncodeHtml(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        }

        return builder.ToString();
    }

    private static string Rot13(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is >= 'a' and <= 'z')
            {
                builder.Append((char)('a' + ((c - 'a' + 13) % 26)));
            }
            else if (c is >= 'A' and <= 'Z')
            {
                builder.Append((char)('A' + ((c - 'A' + 13) % 26)));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string BytesToText(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return $"非 UTF-8 字节（{bytes.Length.ToString(CultureInfo.InvariantCulture)} B）：{ProtocolToolbox.ToHex(bytes)}";
        }
    }
}
