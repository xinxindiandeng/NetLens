namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>list</c>：列出全部会话（按显示宽度对齐，表头与页脚随语言切换）。</summary>
internal sealed class ListCommand
{
    private readonly ListSessionsUseCase _useCase;

    public ListCommand(ListSessionsUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var result = await _useCase.ExecuteAsync(ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var sessions = result.Value!;
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Id"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Name"))
            .AddColumn(ctx.T("Hdr.Mode"))
            .AddColumn(ctx.T("Hdr.State"))
            .AddColumn(ctx.T("Hdr.Packets"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Bytes"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.StartedAt"));
        foreach (var session in sessions)
        {
            table.AddRow(
                session.Id.ToString(CultureInfo.InvariantCulture),
                session.Name,
                session.Mode.ToString(),
                session.State.ToString(),
                session.PacketCount.ToString(CultureInfo.InvariantCulture),
                session.ByteCount.ToString(CultureInfo.InvariantCulture),
                session.StartedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.List.Footer", sessions.Count));
        if (sessions.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.List.EmptyHint"));
        }

        return 0;
    }
}
