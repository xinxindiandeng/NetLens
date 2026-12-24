namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;

/// <summary>
/// 命令 <c>capture</c>：控制台实时抓包。
/// <c>--list</c> 列出网络接口；否则经 <see cref="StartCaptureUseCase"/> 抓包，逐包实时打印并支持 Ctrl+C 优雅收尾与 pcapng 导出。
/// </summary>
internal sealed class CaptureCommand
{
    private const int DefaultSnapLen = 262144;
    private const int MinSnapLen = 68;
    private const int MaxSnapLen = 262144;
    private const int ProcessColumnWidth = 24;

    private readonly StartCaptureUseCase _start;
    private readonly ListNetworkInterfacesUseCase _list;
    private readonly GetAppCaptureSummaryUseCase? _appSummary;

    public CaptureCommand(
        StartCaptureUseCase start,
        ListNetworkInterfacesUseCase list,
        GetAppCaptureSummaryUseCase? appSummary = null)
    {
        _start = start;
        _list = list;
        _appSummary = appSummary;
    }

    public Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct) =>
        invocation.Flag("--list") ? ListAsync(ctx, ct) : CaptureAsync(invocation, ctx, ct);

    private async Task<int> ListAsync(CliContext ctx, CancellationToken ct)
    {
        var result = await _list.ExecuteAsync(ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var listing = result.Value!;
        if (!listing.Available)
        {
            ctx.Error.WriteLine(ctx.F("Out.Capture.ListUnavailable", listing.UnavailableReason ?? string.Empty));
            return 1;
        }

        if (listing.Items.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Capture.ListEmpty"));
            return 0;
        }

        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Index"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Name"))
            .AddColumn(ctx.T("Hdr.Addresses"))
            .AddColumn(ctx.T("Hdr.State"))
            .AddColumn(ctx.T("Hdr.Type"))
            .AddColumn(ctx.T("Hdr.DeviceId"));
        for (var i = 0; i < listing.Items.Count; i++)
        {
            var item = listing.Items[i];
            table.AddRow(
                (i + 1).ToString(CultureInfo.InvariantCulture),
                item.Name,
                item.Addresses.Count == 0 ? "-" : string.Join(", ", item.Addresses),
                item.IsUp ? ctx.T("Out.Capture.Up") : ctx.T("Out.Capture.Down"),
                item.IsLoopback ? ctx.T("Out.Capture.Loopback") : ctx.T("Out.Capture.Interface"),
                item.Id);
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.Capture.ListFooter", listing.Items.Count));
        return 0;
    }

    private async Task<int> CaptureAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (invocation.Flag("--promisc") && invocation.Flag("--no-promisc"))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.Conflict", "--promisc", "--no-promisc"));
        }

        var snapLen = DefaultSnapLen;
        if (invocation.GetOption("--snaplen") is { } snapText)
        {
            if (!CliNumbers.TryInt(snapText, out snapLen))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "--snaplen"));
            }

            if (snapLen is < MinSnapLen or > MaxSnapLen)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--snaplen", MinSnapLen, MaxSnapLen));
            }
        }

        var appSelectors = invocation.GetAll("--app").Where(value => value is not null).Select(value => value!).ToList();
        var excludeSelectors = invocation.GetAll("--exclude-app").Where(value => value is not null).Select(value => value!).ToList();
        var includeChildren = invocation.Flag("--children");
        if (appSelectors.Count == 0 && excludeSelectors.Count > 0)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--exclude-app", "--app"));
        }

        if (includeChildren && appSelectors.Count == 0)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--children", "--app"));
        }

        double? seconds = null;
        if (invocation.GetOption("--duration") is { } durationText)
        {
            if (!CliNumbers.TryDouble(durationText, out var parsedSeconds) || parsedSeconds <= 0)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.PositiveNumberOption", "--duration"));
            }

            seconds = parsedSeconds;
        }

        long? maxPackets = null;
        if (invocation.GetOption("--max") is { } maxText)
        {
            if (!CliNumbers.TryLong(maxText, out var parsedMax) || parsedMax <= 0)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--max"));
            }

            maxPackets = parsedMax;
        }

        ProxyOptionsDto? proxy = null;
        if (invocation.GetOption("--proxy") is { } proxyText)
        {
            if (!CliNumbers.TryInt(proxyText, out var proxyPort) || proxyPort is < 1 or > 65535)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--proxy", 1, 65535));
            }

            proxy = new ProxyOptionsDto(Port: proxyPort);
        }

        if (invocation.GetOption("--proxy-auth") is { } proxyAuthText)
        {
            if (proxy is null)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--proxy-auth", "--proxy"));
            }

            var separator = proxyAuthText.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0 || separator == proxyAuthText.Length - 1)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.ProxyAuthFormat", "--proxy-auth"));
            }

            proxy = proxy with
            {
                Socks5Username = proxyAuthText[..separator],
                Socks5Password = proxyAuthText[(separator + 1)..],
            };
        }

        if (invocation.GetOption("--upstream") is { } upstreamText)
        {
            if (proxy is null)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--upstream", "--proxy"));
            }

            proxy = proxy with { UpstreamProxy = upstreamText };
        }

        var systemProxy = invocation.Flag("--system-proxy");
        if (systemProxy && proxy is null)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--system-proxy", "--proxy"));
        }

        var request = new StartCaptureRequestDto(
            Interface: invocation.GetOption("--iface"),
            SessionName: invocation.GetOption("--name"),
            BpfFilter: invocation.GetOption("--bpf"),
            SnapLen: snapLen,
            Promiscuous: !invocation.Flag("--no-promisc"),
            Duration: seconds is { } value ? TimeSpan.FromSeconds(value) : null,
            MaxPackets: maxPackets,
            OutputFile: invocation.GetOption("--output"),
            Apps: appSelectors.Count == 0 ? null : appSelectors,
            ExcludeApps: excludeSelectors.Count == 0 ? null : excludeSelectors,
            IncludeChildren: includeChildren,
            Proxy: proxy,
            EnableSystemProxy: systemProxy);

        var quiet = invocation.Flag("--quiet");
        if (proxy is not null && !quiet)
        {
            ctx.Output.WriteLine(ctx.F(
                "Out.Capture.ProxyListening",
                proxy.ListenAddress ?? "127.0.0.1",
                proxy.Port,
                systemProxy ? ctx.T("Out.Capture.SystemProxyOn") : ctx.T("Out.Capture.SystemProxyOff")));
        }
        var headerPrinted = false;
        var hasApps = appSelectors.Count > 0;
        var interfaceLabel = invocation.GetOption("--iface") ?? "auto";
        var filterLabel = invocation.GetOption("--bpf") ?? "*";
        var appsLabel = hasApps
            ? string.Join(", ", appSelectors) +
              (includeChildren ? ctx.T("Out.Capture.IncludeChildren") : string.Empty) +
              (excludeSelectors.Count > 0
                  ? " " + ctx.F("Out.Capture.ExcludeApps", string.Join(", ", excludeSelectors))
                  : string.Empty)
            : string.Empty;
        void OnPacket(PacketRecord record)
        {
            if (quiet)
            {
                return;
            }

            if (!headerPrinted)
            {
                // 首个包到达时才打印开始行与表头：接口解析/BPF 编译/权限等失败时不输出误导性的“开始抓包”。
                ctx.Output.WriteLine(ctx.F("Out.Capture.Starting", interfaceLabel, filterLabel));
                if (hasApps)
                {
                    ctx.Output.WriteLine(ctx.F("Out.Capture.ScopeApps", appsLabel));
                }

                ctx.Output.WriteLine(BuildLiveHeader(ctx, hasApps));
                headerPrinted = true;
            }

            ctx.Output.WriteLine(FormatLiveRow(record, hasApps));
        }

        // Ctrl+C 时在 stderr 给出一次收尾提示（不打断 stdout 的逐包输出）。
        using var registration = ct.Register(() => ctx.Error.WriteLine(ctx.T("Out.Capture.Interrupted")));

        var result = await _start.ExecuteAsync(request, OnPacket, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var dto = result.Value!;
        ctx.Output.WriteLine(ctx.F(
            "Out.Capture.Finished",
            dto.SessionId,
            dto.Name,
            dto.InterfaceName,
            dto.PacketCount,
            dto.ByteCount,
            dto.ElapsedSeconds));
        if (dto.OutputFile is not null)
        {
            ctx.Output.WriteLine(ctx.F("Out.Capture.Exported", dto.OutputFile, dto.ExportedBytes));
        }

        if (dto.Proxy?.Warning is { Length: > 0 } proxyWarning)
        {
            ctx.Output.WriteLine(ctx.F("Out.Capture.ProxyWarning", proxyWarning));
        }

        if (dto.Proxy?.Recording is { } recording)
        {
            ctx.Output.WriteLine(ctx.F(
                "Out.Capture.ProxyRecorded",
                recording.SessionId,
                recording.Connections,
                recording.DecryptedConnections,
                recording.Packets,
                recording.Bytes,
                recording.Exchanges,
                recording.Http2Connections,
                recording.Http2Exchanges,
                recording.WebSocketMessages));
        }

        if (dto.PacketCount == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Capture.NoPackets"));
        }

        if (hasApps && _appSummary is not null)
        {
            // 收尾查询不沿用已被 Ctrl+C 取消的令牌，保证已落库的归属仍能汇总打印。
            await PrintAppSummaryAsync(ctx, dto.SessionId, CancellationToken.None).ConfigureAwait(false);
        }

        return 0;
    }

    private async Task PrintAppSummaryAsync(CliContext ctx, long sessionId, CancellationToken ct)
    {
        var result = await _appSummary!.ExecuteAsync(new GetAppCaptureSummaryQuery(sessionId), ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            ctx.Error.WriteLine(ctx.F("Out.Capture.AppSummaryFailed", result.Error!.Message));
            return;
        }

        var summary = result.Value!;
        if (summary.Apps.Count > 0)
        {
            var table = new CliTable()
                .AddColumn(ctx.T("Hdr.App"))
                .AddColumn(ctx.T("Hdr.Packets"), rightAlign: true)
                .AddColumn(ctx.T("Hdr.Bytes"), rightAlign: true)
                .AddColumn(ctx.T("Hdr.FlowCount"), rightAlign: true);
            foreach (var app in summary.Apps)
            {
                table.AddRow(
                    app.Name.Length == 0 ? app.AppId : app.Name,
                    app.PacketCount.ToString(CultureInfo.InvariantCulture),
                    app.ByteCount.ToString(CultureInfo.InvariantCulture),
                    app.FlowCount.ToString(CultureInfo.InvariantCulture));
            }

            table.Print(ctx.Output);
        }

        var ratio = (summary.Stats.UnattributedRatio * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        ctx.Output.WriteLine(ctx.F(
            "Out.Capture.AppSummary",
            sessionId,
            summary.Apps.Count,
            summary.Stats.AttributedPackets,
            summary.Stats.PacketCount,
            ratio));
        foreach (var warning in summary.Warnings)
        {
            ctx.Output.WriteLine(ctx.F("Out.Capture.AppSummaryWarning", warning));
        }
    }

    private static string BuildLiveHeader(CliContext ctx, bool includeProcess)
    {
        var parts = new List<string>
        {
            TextWidth.PadLeft(ctx.T("Hdr.Sequence"), 6),
            TextWidth.PadRight(ctx.T("Hdr.Time"), 23),
            TextWidth.PadRight(ctx.T("Hdr.Protocol"), 10),
            TextWidth.PadRight(ctx.T("Hdr.App"), 8),
        };
        if (includeProcess)
        {
            parts.Add(TextWidth.PadRight(ctx.T("Hdr.Process"), ProcessColumnWidth));
        }

        parts.Add(TextWidth.PadRight(ctx.T("Hdr.Direction"), 8));
        parts.Add(TextWidth.PadLeft(ctx.T("Hdr.Length"), 6));
        parts.Add(ctx.T("Hdr.FlowSummary"));
        return string.Join(' ', parts);
    }

    private static string FormatLiveRow(PacketRecord record, bool includeProcess)
    {
        var length = record.CapturedLength == record.OriginalLength
            ? record.CapturedLength.ToString(CultureInfo.InvariantCulture)
            : $"{record.CapturedLength.ToString(CultureInfo.InvariantCulture)}/{record.OriginalLength.ToString(CultureInfo.InvariantCulture)}";
        var parts = new List<string>
        {
            TextWidth.PadLeft(record.Sequence.ToString(CultureInfo.InvariantCulture), 6),
            record.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            TextWidth.PadRight(record.TopProtocol.ToString(), 10),
            TextWidth.PadRight(record.AppProtocol.ToString(), 8),
        };
        if (includeProcess)
        {
            var process = record.Ownership is { } owner
                ? $"{owner.ProcessName}({owner.Pid.ToString(CultureInfo.InvariantCulture)})"
                : "-";
            parts.Add(TextWidth.PadRight(TextWidth.Truncate(process, ProcessColumnWidth), ProcessColumnWidth));
        }

        parts.Add(TextWidth.PadRight(record.Direction.ToString(), 8));
        parts.Add(TextWidth.PadLeft(length, 6));
        parts.Add(record.FlowKey?.ToString() ?? "-");
        return string.Join(' ', parts);
    }
}
