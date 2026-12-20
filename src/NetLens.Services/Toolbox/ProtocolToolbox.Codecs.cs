namespace NetLens.Services.Toolbox;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>协议工具箱：编码/文本类工具（Hex、Base64、URL、JSON）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>Hex ↔ 文本：像 Hex 就解码成文本，否则把文本编码成 Hex。</summary>
    internal static string HexOrText(string text)
    {
        if (!LooksLikeHex(text))
        {
            var encoded = Encoding.UTF8.GetBytes(text);
            return $"文本 → Hex：{ToHex(encoded)}（{encoded.Length} B）";
        }

        var bytes = ParseHex(text);
        var readable = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
        {
            readable.Append(b is >= 0x20 and <= 0x7e ? (char)b : '·');
        }

        return $"Hex → 文本：{readable}（{bytes.Length} B）\n规范化 Hex：{ToHex(bytes)}";
    }

    /// <summary>Base64：能解码就解码，否则把输入按 UTF-8 编码。</summary>
    internal static string Base64(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入 Base64 或要编码的文本。");
        }

        Span<byte> buffer = text.Length <= 4096 ? stackalloc byte[text.Length] : new byte[text.Length];
        if (text.Length % 4 == 0 && Convert.TryFromBase64String(text, buffer, out var written))
        {
            var bytes = buffer[..written];
            var asText = Encoding.UTF8.GetString(bytes);
            var printable = asText.Count(c => c is >= ' ' and <= '~' || c > 0x7f);
            if (printable == asText.Length)
            {
                return $"Base64 → 文本：{asText}（{bytes.Length} B）";
            }

            return $"Base64 → Hex：{ToHex(bytes)}（{bytes.Length} B，非纯文本）";
        }

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        return $"文本 → Base64：{encoded}（原 {Encoding.UTF8.GetByteCount(text)} B）";
    }

    /// <summary>URL：含百分号编码时解码并拆解，否则做百分号编码。</summary>
    internal static string Url(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入 URL 或要编码的文本。");
        }

        if (text.Contains('%', StringComparison.Ordinal) || text.Contains('?', StringComparison.Ordinal))
        {
            var decoded = Uri.UnescapeDataString(text);
            var builder = new StringBuilder();
            builder.Append("解码后：").AppendLine(decoded);
            if (Uri.TryCreate(decoded, UriKind.Absolute, out var uri))
            {
                builder.Append("scheme：").AppendLine(uri.Scheme);
                builder.Append("host：").Append(uri.Host).Append("    端口：").AppendLine(uri.IsDefaultPort ? "(默认)" : uri.Port.ToString(CultureInfo.InvariantCulture));
                builder.Append("path：").AppendLine(uri.AbsolutePath);
                builder.Append("query：").AppendLine(uri.Query.Length == 0 ? "(空)" : uri.Query);
            }
            else
            {
                builder.Append("（不是绝对 URL，只做了百分号解码）");
            }

            return builder.ToString().TrimEnd();
        }

        return $"百分号编码：{Uri.EscapeDataString(text)}";
    }

    /// <summary>JSON 美化：解析失败给出中文原因。</summary>
    internal static string Json(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 JSON 内容。");
        }

        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return JsonSerializer.Serialize(document.RootElement, IndentedJson);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"JSON 解析失败：{ex.Message}");
        }
    }
}
