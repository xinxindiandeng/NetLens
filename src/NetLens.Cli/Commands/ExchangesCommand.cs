namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;

/// <summary>命令 <c>exchanges &lt;sessionId&gt;</c>：列出会话内 HTTP 事务（可按方法/状态码/主机/路径/流过滤）。</summary>
internal sealed class ExchangesCommand
{
    private readonly ListExchangesUseCase _useCase;

    public ExchangesCommand(ListExchangesUseCase useCase) => _useCase = useCase;

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId"));
        }

        long? flowId = null;
        if (invocation.GetOption("--flow") is { } flowText)
        {
            if (!CliNumbers.TryLong(flowText, out var parsedFlow))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "--flow"));
            }

            flowId = parsedFlow;
        }

        int? status = null;
        if (invocation.GetOption("--status") is { } statusText)
        {
            if (!CliNumbers.TryInt(statusText, out var parsedStatus))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "--status"));
            }

            status = parsedStatus;
        }

        var limit = 2000;
        if (invocation.GetOption("--limit") is { } limitText && (!CliNumbers.TryInt(limitText, out limit) || limit <= 0))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--limit"));
        }

        var query = new ExchangeQuery(
            sessionId,
            flowId,
            invocation.GetOption("--method"),
            status,
            invocation.GetOption("--host"),
            invocation.GetOption("--path"),
            limit);
        var result = await _useCase.ExecuteAsync(query, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        Print(ctx, result.Value!);
        return 0;
    }

    private static void Print(CliContext ctx, IReadOnlyList<ExchangeSummaryDto> exchanges)
    {
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.ExchangeId"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.FlowId"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Method"))
            .AddColumn(ctx.T("Hdr.Status"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.DurationMs"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.RequestBytes"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.ResponseBytes"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Time"))
            .AddColumn(ctx.T("Hdr.Url"));
        foreach (var exchange in exchanges)
        {
            table.AddRow(
                exchange.Id.ToString(CultureInfo.InvariantCulture),
                exchange.FlowId.ToString(CultureInfo.InvariantCulture),
                exchange.Method,
                exchange.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "-",
                exchange.DurationMs.ToString("0.##", CultureInfo.InvariantCulture),
                exchange.RequestBytes.ToString(CultureInfo.InvariantCulture),
                exchange.ResponseBytes.ToString(CultureInfo.InvariantCulture),
                exchange.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                exchange.Url);
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.Exchanges.Footer", exchanges.Count));
    }
}
