namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// curl 脚本导出器（M08，文本导出家族）：把应用层 HTTP 事务逐条转为可执行的 bash curl 命令。
/// 只写流、不接触路径与 UI；敏感请求头默认脱敏，Host / Content-Length / Transfer-Encoding 交给 curl 自动生成。
/// </summary>
public sealed class CurlExporter
{
    /// <summary>导出器标识。</summary>
    public const string ExporterId = "curl";

    /// <summary>导出文件扩展名。</summary>
    public const string Extension = ".sh";

    /// <summary>把一组 HTTP 事务写入 bash 脚本流（UTF-8 无 BOM、LF 行尾；每条命令前以注释标出序号、方法与响应）。</summary>
    /// <param name="exchanges">要导出的事务（按给定顺序写入）。</param>
    /// <param name="output">目标输出流。</param>
    /// <param name="options">导出选项；<c>null</c> 使用默认值（含请求头与请求体）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async ValueTask ExportAsync(
        IReadOnlyList<Exchange> exchanges,
        Stream output,
        CurlExportOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        ArgumentNullException.ThrowIfNull(output);
        var effective = options ?? new CurlExportOptions();
        var builder = new StringBuilder();
        builder.Append("#!/usr/bin/env bash\n");
        builder.Append("# NetLens curl 导出：").Append(exchanges.Count.ToString(CultureInfo.InvariantCulture)).Append(" 条 HTTP 事务\n");
        builder.Append("# 说明：敏感请求头默认脱敏为 <已脱敏>，请按需替换；Host / Content-Length / Transfer-Encoding 交给 curl 自动生成。\n");
        builder.Append("# 每条命令前的注释标出序号、方法与响应状态，空行仅作分隔。\n");
        for (var i = 0; i < exchanges.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            builder.Append('\n');
            AppendExchange(builder, exchanges[i], i + 1, effective);
        }

        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(builder.ToString());
        await output.WriteAsync(bytes, ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
    }

    private static void AppendExchange(StringBuilder builder, Exchange exchange, int index, CurlExportOptions options)
    {
        var request = exchange.Request;
        var url = request.Url.AbsoluteUri;
        builder.Append("# [").Append(index.ToString(CultureInfo.InvariantCulture)).Append("] ")
            .Append(SanitizeToken(request.Method)).Append(' ').Append(url);
        if (exchange.Response is { } response)
        {
            builder.Append(" → ").Append(response.StatusCode.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(SanitizeLine(response.ReasonPhrase));
        }
        else
        {
            builder.Append(" → 无响应");
            if (!string.IsNullOrWhiteSpace(exchange.Error))
            {
                builder.Append('（').Append(SanitizeLine(exchange.Error)).Append('）');
            }
        }

        if (ExportTextFormat.ElapsedMilliseconds(exchange.Timing) is { } elapsed)
        {
            builder.Append(" · ").Append(elapsed.ToString("0.#", CultureInfo.InvariantCulture)).Append(" ms");
        }

        builder.Append('\n');
        builder.Append("curl -X ").Append(SanitizeToken(request.Method))
            .Append(" '").Append(EscapeSingleQuotes(url)).Append('\'');

        var redacted = new List<string>();
        if (options.IncludeHeaders)
        {
            foreach (var header in request.Headers)
            {
                if (IsGeneratedByCurl(header.Key))
                {
                    continue;
                }

                var sensitive = ExportTextFormat.IsSensitiveHeader(header.Key);
                if (sensitive)
                {
                    redacted.Add(header.Key);
                }

                var shown = sensitive ? "<已脱敏>" : SanitizeLine(header.Value);
                builder.Append(" \\\n  -H '")
                    .Append(EscapeSingleQuotes(header.Key)).Append(": ")
                    .Append(EscapeSingleQuotes(shown)).Append('\'');
            }
        }

        var omittedBinaryBody = false;
        if (options.IncludeBody && request.Body.RawLength > 0)
        {
            var decoded = request.Body.Decode();
            if (decoded.Length > 0 && ExportTextFormat.IsTextual(request.Body.ContentType, decoded.Span))
            {
                var text = ExportTextFormat.ResolveEncoding(request.Body.Charset).GetString(decoded.Span);
                builder.Append(" \\\n  --data-raw '").Append(EscapeSingleQuotes(text)).Append('\'');
            }
            else if (decoded.Length > 0)
            {
                omittedBinaryBody = true;
            }
        }

        builder.Append('\n');
        if (redacted.Count > 0)
        {
            builder.Append("# 已脱敏的请求头：").Append(string.Join("、", redacted.Distinct(StringComparer.OrdinalIgnoreCase)))
                .Append("（原值未输出，请按需替换）\n");
        }

        if (omittedBinaryBody)
        {
            builder.Append("# 请求体为二进制（").Append(request.Body.RawLength.ToString(CultureInfo.InvariantCulture)).Append(" B），已省略\n");
        }
    }

    private static bool IsGeneratedByCurl(string name) =>
        string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase);

    private static string EscapeSingleQuotes(string text) => text.Replace("'", "'\\''", StringComparison.Ordinal);

    private static string SanitizeToken(string text) =>
        SanitizeLine(text).Trim().ToUpperInvariant();

    private static string SanitizeLine(string text) =>
        text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');
}
