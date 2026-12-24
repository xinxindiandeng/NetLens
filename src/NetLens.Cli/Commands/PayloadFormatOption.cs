namespace NetLens.Cli.Commands;

using NetLens.Kernel.Models;

/// <summary>载荷导出格式选项解析（<c>--format hex|base64|raw|text</c>，缺省 <see cref="PayloadExportFormat.Hex"/>）。</summary>
internal static class PayloadFormatOption
{
    /// <summary>合法取值说明（用于用法错误与帮助）。</summary>
    public const string Choices = "hex, base64, raw, text";

    /// <summary>解析载荷导出格式；未给出时取 <see cref="PayloadExportFormat.Hex"/>。</summary>
    /// <param name="text">选项原文（可为 <c>null</c>）。</param>
    /// <param name="format">解析结果。</param>
    public static bool TryParse(string? text, out PayloadExportFormat format)
    {
        format = PayloadExportFormat.Hex;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "hex":
                format = PayloadExportFormat.Hex;
                return true;
            case "base64" or "b64":
                format = PayloadExportFormat.Base64;
                return true;
            case "raw" or "bin":
                format = PayloadExportFormat.Raw;
                return true;
            case "text" or "txt":
                format = PayloadExportFormat.Text;
                return true;
            default:
                return false;
        }
    }
}
