namespace NetLens.Modules.Classification;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>内容类型分类器（Order=20）：HTTP Content-Type 头优先，其次按负载魔数/文本特征嗅探。</summary>
public sealed class ContentTypeClassifier : IClassifier
{
    /// <inheritdoc />
    public string Id => "content-type";

    /// <inheritdoc />
    public int Order => 20;

    /// <inheritdoc />
    public ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct)
    {
        var header = input.Dissection?.Layer("http")?.Field("http.content_type")?.Value as string;
        if (!string.IsNullOrWhiteSpace(header))
        {
            var mediaType = NormalizeMediaType(header);
            if (mediaType is not null)
            {
                return ValueTask.FromResult(new ClassificationContribution(
                    ContentType: mediaType,
                    Confidence: 0.95,
                    Evidence: $"HTTP Content-Type: {mediaType}"));
            }
        }

        if (input.Dissection?.Layer("http") is not null)
        {
            return ValueTask.FromResult(ClassificationContribution.None);
        }

        var (sniffed, evidence, confidence) = Sniff(input.PayloadSample.Span);
        return ValueTask.FromResult(sniffed is null
            ? ClassificationContribution.None
            : new ClassificationContribution(ContentType: sniffed, Confidence: confidence, Evidence: evidence));
    }

    private static string? NormalizeMediaType(string header)
    {
        var semicolon = header.IndexOf(';', StringComparison.Ordinal);
        var media = (semicolon >= 0 ? header[..semicolon] : header).Trim().ToLowerInvariant();
        return media.Length == 0 ? null : media;
    }

    private static (string? ContentType, string? Evidence, double Confidence) Sniff(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return (null, null, 0);
        }

        if (payload.Length >= 2 && payload[0] == 0x1F && payload[1] == 0x8B)
        {
            return ("application/gzip", "魔数 1F 8B", 0.9);
        }

        if (payload.Length >= 4 && payload[0] == 0x89 && payload[1] == 0x50 && payload[2] == 0x4E && payload[3] == 0x47)
        {
            return ("image/png", "魔数 89 50 4E 47", 0.95);
        }

        if (payload.Length >= 3 && payload[0] == 0xFF && payload[1] == 0xD8 && payload[2] == 0xFF)
        {
            return ("image/jpeg", "魔数 FF D8 FF", 0.95);
        }

        if (payload.StartsWith("%PDF-"u8))
        {
            return ("application/pdf", "魔数 %PDF-", 0.95);
        }

        if (payload.Length >= 4 && payload[0] == 0x50 && payload[1] == 0x4B && payload[2] == 0x03 && payload[3] == 0x04)
        {
            return ("application/zip", "魔数 50 4B 03 04", 0.9);
        }

        var text = Encoding.Latin1.GetString(payload[..Math.Min(payload.Length, 512)]).TrimStart();
        if (text.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || text.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
        {
            return ("text/html", "文本以 HTML 开头", 0.8);
        }

        if (text.StartsWith('{') || text.StartsWith('['))
        {
            return ("application/json", "文本以 JSON 起始符开头", 0.6);
        }

        return IsMostlyPrintable(payload) ? ("text/plain", "可打印文本占比高", 0.4) : (null, null, 0);
    }

    private static bool IsMostlyPrintable(ReadOnlySpan<byte> payload)
    {
        var sample = payload[..Math.Min(payload.Length, 64)];
        var printable = 0;
        foreach (var value in sample)
        {
            if (value is (>= 0x20 and < 0x7F) or (byte)'\r' or (byte)'\n' or (byte)'\t')
            {
                printable++;
            }
        }

        return sample.Length > 0 && printable * 100 >= sample.Length * 85;
    }
}
