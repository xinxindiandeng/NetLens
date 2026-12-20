namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>apps</c>：列出当前运行中的应用进程，序号供 <c>capture --app</c> 选择。</summary>
internal sealed class AppsCommand
{
    private readonly ListRunningAppsUseCase _apps;

    public AppsCommand(ListRunningAppsUseCase apps) => _apps = apps;

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        _ = invocation;
        var result = await _apps.ExecuteAsync(ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var listing = result.Value!;
        if (!listing.Available)
        {
            ctx.Error.WriteLine(ctx.F("Out.Apps.Unavailable", listing.UnavailableReason ?? string.Empty));
            return 1;
        }

        if (listing.Items.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Apps.Empty"));
            return 0;
        }

        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Index"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Pid"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Name"))
            .AddColumn(ctx.T("Hdr.Path"));
        for (var i = 0; i < listing.Items.Count; i++)
        {
            var item = listing.Items[i];
            table.AddRow(
                (i + 1).ToString(CultureInfo.InvariantCulture),
                item.Pid.ToString(CultureInfo.InvariantCulture),
                item.Name,
                item.Path ?? "-");
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.Apps.Footer", listing.Items.Count));
        return 0;
    }
}
