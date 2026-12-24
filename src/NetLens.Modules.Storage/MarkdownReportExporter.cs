namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// Markdown 报告导出器（M08，文本导出家族）：生成「会话概览 + 事务汇总表 + 逐事务请求/响应明细」报告。
/// 只写流、不接触路径与 UI；敏感头脱敏、正文按字节上限截断、表格与围栏按 Markdown 规则转义。
/// </summary>
public sealed class MarkdownReportExporter
{
    /// <summary>导出器标识。</summary>
    public const string ExporterId = "markdown";

    /// <summary>导出文件扩展名。</summary>
    public const string Extension = ".md";

    private static readonly string[] StatusBucketLabels = ["1xx", "2xx", "3xx", "4xx", "5xx", "其他"];

    /// <summary>把一组 HTTP 事务写入 Markdown 报告流（UTF-8 无 BOM、LF 行尾）。</summary>
    /// <param name="exchanges">要导出的事务（按给定顺序编号）。</param>
    /// <param name="output">目标输出流。</param>
    /// <param name="options">导出选项；<c>null</c> 使用默认值。</param>
    /// <param name="session">会话元数据（提供时在标题区展示会话编号与名称）。</param>
    /// <param name="generatedAt">报告生成时间（<c>null</c> 时不写生成时间）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async ValueTask ExportAsync(
        IReadOnlyList<Exchange> exchanges,
        Stream output,
        MarkdownReportOptions? options = null,
        SessionInfo? session = null,
        DateTimeOffset? generatedAt = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        ArgumentNullException.ThrowIfNull(output);
        var effective = options ?? new MarkdownReportOptions();
        var builder = new StringBuilder();
        AppendHeader(builder, session, generatedAt, effective);
        AppendOverview(builder, exchanges);
        AppendSummaryTable(builder, exchanges);
        AppendDetails(builder, exchanges, effective, ct);

        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(builder.ToString());
        await output.WriteAsync(bytes, ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
    }

    private static void AppendHeader(StringBuilder builder, SessionInfo? session, DateTimeOffset? generatedAt, MarkdownReportOptions options)
    {
        builder.Append("# NetLens 流量分析报告\n\n");
        builder.Append("> 由 NetLens 导出");
        if (generatedAt is { } at)
        {
            builder.Append(" · 生成时间：").Append(FormatUtc(at));
        }

        if (session is { } info)
        {
            builder.Append(" · 会话 #").Append(info.Id.ToString(CultureInfo.InvariantCulture))
                .Append('（').Append(ExportTextFormat.EscapeTableCell(info.Name)).Append('）');
        }

        builder.Append('\n');
        builder.Append("\n> 敏感头（Authorization、Cookie、Set-Cookie 等）已脱敏为 `<已脱敏>`；");
        builder.Append("正文最多展示 ").Append(Math.Max(0, options.MaxBodyBytes).ToString(CultureInfo.InvariantCulture)).Append(" B，超出会标注截断。\n\n");
    }

    private static void AppendOverview(StringBuilder builder, IReadOnlyList<Exchange> exchanges)
    {
        var withResponse = 0;
        var errors = 0;
        var requestBytes = 0L;
        var responseBytes = 0L;
        var durations = new List<double>();
        var buckets = new int[StatusBucketLabels.Length];
        foreach (var exchange in exchanges)
        {
            if (exchange.Response is { } response)
            {
                withResponse++;
                buckets[BucketIndex(response.StatusCode)]++;
                responseBytes += response.Body.RawLength;
            }

            if (!string.IsNullOrWhiteSpace(exchange.Error))
            {
                errors++;
            }

            requestBytes += exchange.Request.Body.RawLength;
            if (ExportTextFormat.ElapsedMilliseconds(exchange.Timing) is { } elapsed)
            {
                durations.Add(elapsed);
            }
        }

        var parts = new List<string>();
        for (var i = 0; i < StatusBucketLabels.Length; i++)
        {
            if (buckets[i] > 0)
            {
                parts.Add(StatusBucketLabels[i] + ": " + buckets[i].ToString(CultureInfo.InvariantCulture));
            }
        }

        builder.Append("## 概览\n\n");
        builder.Append("| 指标 | 数值 |\n| --- | --- |\n");
        builder.Append("| 事务总数 | ").Append(exchanges.Count.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        builder.Append("| 有响应 / 无响应 | ").Append(withResponse.ToString(CultureInfo.InvariantCulture)).Append(" / ")
            .Append((exchanges.Count - withResponse).ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        builder.Append("| 状态码分布 | ").Append(parts.Count == 0 ? "（无响应）" : string.Join("、", parts)).Append(" |\n");
        builder.Append("| 异常事务（Error 非空） | ").Append(errors.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
        builder.Append("| 平均耗时 | ").Append(durations.Count == 0 ? "—" : durations.Average().ToString("0.#", CultureInfo.InvariantCulture) + " ms").Append(" |\n");
        builder.Append("| 最大耗时 | ").Append(durations.Count == 0 ? "—" : durations.Max().ToString("0.#", CultureInfo.InvariantCulture) + " ms").Append(" |\n");
        builder.Append("| 请求体总量 | ").Append(requestBytes.ToString(CultureInfo.InvariantCulture)).Append(" B |\n");
        builder.Append("| 响应体总量 | ").Append(responseBytes.ToString(CultureInfo.InvariantCulture)).Append(" B |\n\n");
    }

    private static void AppendSummaryTable(StringBuilder builder, IReadOnlyList<Exchange> exchanges)
    {
        builder.Append("## 事务列表\n\n");
        builder.Append("| # | 方法 | URL | 状态 | 耗时 (ms) | 请求体 (B) | 响应体 (B) |\n");
        builder.Append("| --- | --- | --- | --- | --- | --- | --- |\n");
        for (var i = 0; i < exchanges.Count; i++)
        {
            var exchange = exchanges[i];
            var status = exchange.Response is { } response
                ? StatusText(response)
                : "无响应";
            var elapsed = ExportTextFormat.ElapsedMilliseconds(exchange.Timing);
            builder.Append("| ").Append((i + 1).ToString(CultureInfo.InvariantCulture))
                .Append(" | ").Append(ExportTextFormat.EscapeTableCell(Sanitize(exchange.Request.Method)))
                .Append(" | ").Append(ExportTextFormat.EscapeTableCell(exchange.Request.Url.AbsoluteUri))
                .Append(" | ").Append(ExportTextFormat.EscapeTableCell(status))
                .Append(" | ").Append(elapsed is { } ms ? ms.ToString("0.#", CultureInfo.InvariantCulture) : "—")
                .Append(" | ").Append(exchange.Request.Body.RawLength.ToString(CultureInfo.InvariantCulture))
                .Append(" | ").Append((exchange.Response?.Body.RawLength ?? 0).ToString(CultureInfo.InvariantCulture))
                .Append(" |\n");
        }

        builder.Append('\n');
    }

    private static void AppendDetails(StringBuilder builder, IReadOnlyList<Exchange> exchanges, MarkdownReportOptions options, CancellationToken ct)
    {
        builder.Append("## 事务详情\n\n");
        for (var i = 0; i < exchanges.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            AppendExchangeDetail(builder, exchanges[i], i + 1, options);
        }
    }

    private static void AppendExchangeDetail(StringBuilder builder, Exchange exchange, int index, MarkdownReportOptions options)
    {
        var request = exchange.Request;
        builder.Append("### ").Append(index.ToString(CultureInfo.InvariantCulture)).Append(". ")
            .Append(Sanitize(request.Method)).Append(' ')
            .Append(Sanitize(request.Url.AbsoluteUri)).Append("\n\n");

        builder.Append("- 协议：").Append(Sanitize(exchange.Protocol));
        if (exchange.Response is { } response)
        {
            builder.Append(" · 状态：").Append(StatusText(response));
        }
        else
        {
            builder.Append(" · 状态：无响应");
        }

        if (ExportTextFormat.ElapsedMilliseconds(exchange.Timing) is { } elapsed)
        {
            builder.Append(" · 耗时：").Append(elapsed.ToString("0.#", CultureInfo.InvariantCulture)).Append(" ms");
        }

        builder.Append(" · 请求时间：").Append(FormatUtc(exchange.Timing.StartedAt));
        builder.Append(" · Flow #").Append(exchange.FlowId.ToString(CultureInfo.InvariantCulture));
        if (exchange.StreamId is { } streamId)
        {
            builder.Append(" · 流 #").Append(streamId.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(exchange.Error))
        {
            builder.Append(" · 异常：").Append(Sanitize(exchange.Error));
        }

        if (exchange.Response is { IsComplete: false })
        {
            builder.Append(" · 响应不完整");
        }

        builder.Append("\n\n#### 请求\n\n");
        builder.Append("```http\n")
            .Append(Sanitize(request.Method)).Append(' ').Append(RequestTarget(request)).Append(' ').Append(Sanitize(request.HttpVersion))
            .Append("\n```\n\n");
        AppendHeaders(builder, request.Headers, options);
        AppendBody(builder, "请求体", request.Body, options);

        builder.Append("#### 响应\n\n");
        if (exchange.Response is not { } reply)
        {
            builder.Append("无响应（未捕获到响应报文）。\n\n");
            return;
        }

        builder.Append("```http\n")
            .Append(Sanitize(reply.HttpVersion)).Append(' ').Append(reply.StatusCode.ToString(CultureInfo.InvariantCulture))
            .Append(' ').Append(Sanitize(reply.ReasonPhrase)).Append("\n```\n\n");
        AppendHeaders(builder, reply.Headers, options);
        AppendBody(builder, "响应体", reply.Body, options);
    }

    private static void AppendHeaders(StringBuilder builder, HttpHeaders headers, MarkdownReportOptions options)
    {
        if (!options.IncludeHeaders)
        {
            return;
        }

        if (headers.Count == 0)
        {
            builder.Append("（无头字段）\n\n");
            return;
        }

        builder.Append("| 头 | 值 |\n| --- | --- |\n");
        foreach (var header in headers)
        {
            var value = ExportTextFormat.IsSensitiveHeader(header.Key) ? "<已脱敏>" : header.Value;
            builder.Append("| ").Append(ExportTextFormat.EscapeTableCell(header.Key))
                .Append(" | ").Append(ExportTextFormat.EscapeTableCell(Sanitize(value))).Append(" |\n");
        }

        builder.Append('\n');
    }

    private static void AppendBody(StringBuilder builder, string label, BodyPayload body, MarkdownReportOptions options)
    {
        if (!options.IncludeBody)
        {
            if (body.RawLength > 0)
            {
                builder.Append("**").Append(label).Append("**：未导出（导出时关闭了正文输出，共 ")
                    .Append(body.RawLength.ToString(CultureInfo.InvariantCulture)).Append(" B）。\n\n");
            }

            return;
        }

        if (body.RawLength == 0)
        {
            return;
        }

        var decoded = body.Decode();
        if (decoded.Length == 0)
        {
            return;
        }

        if (!ExportTextFormat.IsTextual(body.ContentType, decoded.Span))
        {
            builder.Append("**").Append(label).Append("**：二进制（")
                .Append(body.RawLength.ToString(CultureInfo.InvariantCulture)).Append(" B，已省略）。\n\n");
            return;
        }

        var (text, truncated, total) = ExportTextFormat.DecodePreview(body, options.MaxBodyBytes);
        var fence = ExportTextFormat.FenceFor(text);
        builder.Append("**").Append(label).Append("**（")
            .Append(ExportTextFormat.EscapeTableCell(body.ContentType ?? "未知类型")).Append('，')
            .Append(total.ToString(CultureInfo.InvariantCulture)).Append(" B）：\n\n");
        builder.Append(fence).Append(ExportTextFormat.LanguageHint(body.ContentType)).Append('\n');
        builder.Append(text);
        if (!text.EndsWith('\n'))
        {
            builder.Append('\n');
        }

        builder.Append(fence).Append("\n\n");
        if (truncated)
        {
            builder.Append("> 正文已截断：原长 ").Append(total.ToString(CultureInfo.InvariantCulture))
                .Append(" B，仅显示前 ").Append(Math.Max(0, options.MaxBodyBytes).ToString(CultureInfo.InvariantCulture)).Append(" B。\n\n");
        }
    }

    private static string RequestTarget(HttpRequestData request)
    {
        var path = string.IsNullOrEmpty(request.Path) ? "/" : request.Path;
        if (string.IsNullOrEmpty(request.QueryString))
        {
            return path;
        }

        return request.QueryString.StartsWith('?') ? path + request.QueryString : path + "?" + request.QueryString;
    }

    private static string StatusText(HttpResponseData response)
    {
        var reason = Sanitize(response.ReasonPhrase).Trim();
        return reason.Length == 0
            ? response.StatusCode.ToString(CultureInfo.InvariantCulture)
            : response.StatusCode.ToString(CultureInfo.InvariantCulture) + " " + reason;
    }

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

    private static int BucketIndex(int statusCode) => (statusCode / 100) switch
    {
        1 => 0,
        2 => 1,
        3 => 2,
        4 => 3,
        5 => 4,
        _ => 5,
    };

    private static string Sanitize(string text) =>
        text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');
}
