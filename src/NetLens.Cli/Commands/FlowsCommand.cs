namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>flows &lt;sessionId&gt;</c>：列出会话内流摘要（流 ID、应用、包数、字节、时间、流键）。</summary>
internal sealed class FlowsCommand
{
    private readonly ListFlowsUseCase _useCase;

    public FlowsCommand(ListFlowsUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId"));
        }

        var result = await _useCase.ExecuteAsync(sessionId, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        Print(ctx, result.Value!);
        return 0;
    }

    private static void Print(CliContext ctx, IReadOnlyList<FlowSummaryDto> flows)
    {
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.FlowId"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.App"))
            .AddColumn(ctx.T("Hdr.Packets"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Bytes"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.FirstAt"))
            .AddColumn(ctx.T("Hdr.FlowKey"));
        foreach (var flow in flows)
        {
            table.AddRow(
                flow.FlowId.ToString(CultureInfo.InvariantCulture),
                flow.Application.ToString(),
                flow.Packets.ToString(CultureInfo.InvariantCulture),
                flow.Bytes.ToString(CultureInfo.InvariantCulture),
                flow.FirstAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                flow.FlowKey);
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.Flows.Footer", flows.Count));
    }
}
