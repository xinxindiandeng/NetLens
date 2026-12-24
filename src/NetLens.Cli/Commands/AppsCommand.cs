namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;

/// <summary>
/// 命令 <c>apps</c>：默认列出当前运行中的应用进程（序号供 <c>capture --app</c> 选择）；
/// <c>--by-app</c> 按 AppIdentity 聚合多开实例为应用候选，支持 <c>--search</c> 过滤与 <c>--include-system</c> 包含系统应用。
/// </summary>
internal sealed class AppsCommand
{
    private readonly ListRunningAppsUseCase _apps;
    private readonly ListCapturableAppsUseCase _capturable;

    public AppsCommand(ListRunningAppsUseCase apps, ListCapturableAppsUseCase capturable)
    {
        _apps = apps;
        _capturable = capturable;
    }

    public Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var byApp = invocation.Flag("--by-app");
        var search = invocation.GetOption("--search");
        var includeSystem = invocation.Flag("--include-system");
        if (!byApp && search is not null)
        {
            return Task.FromResult(CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--search", "--by-app")));
        }

        if (!byApp && includeSystem)
        {
            return Task.FromResult(CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--include-system", "--by-app")));
        }

        return byApp ? ByAppAsync(search, includeSystem, ctx, ct) : ProcessesAsync(ctx, ct);
    }

    private async Task<int> ProcessesAsync(CliContext ctx, CancellationToken ct)
    {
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

    private async Task<int> ByAppAsync(string? search, bool includeSystem, CliContext ctx, CancellationToken ct)
    {
        var result = await _capturable.ExecuteAsync(new ListCapturableAppsQuery(search, includeSystem), ct).ConfigureAwait(false);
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
            ctx.Output.WriteLine(ctx.T("Out.Apps.EmptyByApp"));
            return 0;
        }

        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Index"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Name"))
            .AddColumn(ctx.T("Hdr.Instances"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Pid"))
            .AddColumn(ctx.T("Hdr.AppId"))
            .AddColumn(ctx.T("Hdr.Path"));
        var totalInstances = 0;
        for (var i = 0; i < listing.Items.Count; i++)
        {
            var item = listing.Items[i];
            totalInstances += item.Instances.Count;
            var pids = string.Join(",", item.Instances.Select(instance => instance.Pid.ToString(CultureInfo.InvariantCulture)));
            table.AddRow(
                (i + 1).ToString(CultureInfo.InvariantCulture),
                item.Name,
                item.Instances.Count.ToString(CultureInfo.InvariantCulture),
                pids,
                item.AppId,
                item.Path ?? "-");
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.Apps.ByAppFooter", listing.Items.Count, totalInstances));
        return 0;
    }
}
