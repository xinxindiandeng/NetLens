namespace NetLens.Cli.Commands;

using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>exchange &lt;sessionId&gt; &lt;exchangeId&gt;</c>：查看单条 HTTP 会话详情。</summary>
internal sealed class ExchangeCommand
{
    private readonly GetExchangeDetailUseCase _useCase;

    public ExchangeCommand(GetExchangeDetailUseCase useCase) => _useCase = useCase;

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId) ||
            !CliNumbers.TryLong(invocation.Positionals[1], out var exchangeId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId / exchangeId"));
        }

        var result = await _useCase.ExecuteAsync(sessionId, exchangeId, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        Print(ctx, result.Value!);
        return 0;
    }

    private static void Print(CliContext ctx, ExchangeDetailDto detail)
    {
        ctx.Output.WriteLine(ctx.F("Out.Exchange.Title", detail.Id, detail.FlowId, detail.Protocol));
        ctx.Output.WriteLine(ctx.F(
            "Out.Exchange.Timing",
            detail.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture),
            $"{detail.DurationMs:0.##} ms",
            FormatMs(detail.TimeToFirstByteMs),
            FormatMs(detail.ContentDownloadMs)));
        if (detail.Client is not null)
        {
            ctx.Output.WriteLine(ctx.F("Out.Exchange.Connection", detail.Client, detail.Server));
        }

        ctx.Output.WriteLine(ctx.F("Out.Exchange.Request", detail.Request.Method, detail.Request.Url, detail.Request.HttpVersion));
        foreach (var header in detail.Request.Headers)
        {
            ctx.Output.WriteLine($"  {header.Name}: {header.Value}");
        }

        if (detail.Request.BodyLength > 0)
        {
            var truncated = detail.Request.BodyTruncated ? ctx.T("Out.Exchange.Truncated") : string.Empty;
            ctx.Output.WriteLine(ctx.F("Out.Exchange.RequestBody", detail.Request.BodyLength, truncated));
            ctx.Output.WriteLine(detail.Request.BodyPreview);
        }

        if (detail.Response is { } response)
        {
            ctx.Output.WriteLine(ctx.F("Out.Exchange.Response", response.HttpVersion, response.StatusCode, response.ReasonPhrase));
            foreach (var header in response.Headers)
            {
                ctx.Output.WriteLine($"  {header.Name}: {header.Value}");
            }

            if (response.BodyLength > 0)
            {
                var truncated = response.BodyTruncated ? ctx.T("Out.Exchange.Truncated") : string.Empty;
                ctx.Output.WriteLine(ctx.F("Out.Exchange.ResponseBody", response.BodyLength, truncated));
                ctx.Output.WriteLine(response.BodyPreview);
            }
        }
        else
        {
            ctx.Output.WriteLine(ctx.T("Out.Exchange.NoResponse"));
        }

        if (detail.Error is not null)
        {
            ctx.Output.WriteLine(ctx.F("Out.Exchange.Note", detail.Error));
        }
    }

    private static string FormatMs(double? value) =>
        value is { } ms ? $"{ms:0.##} ms" : "-";
}
