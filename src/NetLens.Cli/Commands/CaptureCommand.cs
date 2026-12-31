namespace NetLens.Cli.Commands;

using System.Globalization;
using System.Text;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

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
    private readonly UpdateCaptureTargetsUseCase? _updateTargets;
    private readonly ListSessionsUseCase? _listSessions;

    public CaptureCommand(
        StartCaptureUseCase start,
        ListNetworkInterfacesUseCase list,
        GetAppCaptureSummaryUseCase? appSummary = null,
        UpdateCaptureTargetsUseCase? updateTargets = null,
        ListSessionsUseCase? listSessions = null)
    {
        _start = start;
        _list = list;
        _appSummary = appSummary;
        _updateTargets = updateTargets;
        _listSessions = listSessions;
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
        // 多网卡（F199 启动入口）：--iface 可重复，多于一个时逐网卡取源并归并到同一会话。
        var interfaceSelectors = invocation.GetAll("--iface").Where(value => value is not null).Select(value => value!).ToList();
        // 逐网卡 BPF（F199 逐卡参数）：--bpf 可重复并与 --iface 顺序配对；只给一个时仍作全局过滤，数量不符由用例返回校验错误。
        var bpfValues = invocation.GetAll("--bpf").Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim()).ToList();
        var excludeSelectors = invocation.GetAll("--exclude-app").Where(value => value is not null).Select(value => value!).ToList();
        var appIds = NormalizeIds(invocation.GetAll("--app-id"));
        var excludeAppIds = NormalizeIds(invocation.GetAll("--exclude-app-id"));
        var includeChildren = invocation.Flag("--children");
        var hasTargets = appSelectors.Count > 0 || appIds.Count > 0;
        if (excludeSelectors.Count > 0 && !hasTargets)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--exclude-app", "--app"));
        }

        if (excludeAppIds.Count > 0 && !hasTargets)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--exclude-app-id", "--app-id"));
        }

        if (includeChildren && !hasTargets)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--children", appIds.Count > 0 ? "--app-id" : "--app"));
        }

        var scopeFile = invocation.GetOption("--scope-file");
        if (scopeFile is { Length: > 0 } && !hasTargets)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--scope-file", appIds.Count > 0 ? "--app-id" : "--app"));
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
            Interface: interfaceSelectors.Count == 0 ? null : interfaceSelectors[0],
            SessionName: invocation.GetOption("--name"),
            BpfFilter: bpfValues.Count == 1 ? bpfValues[0] : null,
            SnapLen: snapLen,
            Promiscuous: !invocation.Flag("--no-promisc"),
            Duration: seconds is { } value ? TimeSpan.FromSeconds(value) : null,
            MaxPackets: maxPackets,
            OutputFile: invocation.GetOption("--output"),
            Apps: appSelectors.Count == 0 ? null : appSelectors,
            ExcludeApps: excludeSelectors.Count == 0 ? null : excludeSelectors,
            IncludeChildren: includeChildren,
            Proxy: proxy,
            EnableSystemProxy: systemProxy,
            AppIds: appIds.Count == 0 ? null : appIds,
            ExcludeAppIds: excludeAppIds.Count == 0 ? null : excludeAppIds,
            Interfaces: interfaceSelectors.Count > 1 ? interfaceSelectors : null,
            BpfFilters: bpfValues.Count > 1 ? bpfValues : null);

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
        var hasApps = hasTargets;
        var interfaceLabel = interfaceSelectors.Count == 0 ? "auto" : string.Join(", ", interfaceSelectors);
        var filterLabel = invocation.GetOption("--bpf") ?? "*";
        var appsLabel = hasApps
            ? string.Join(", ", appSelectors) +
              (appIds.Count > 0
                  ? (appSelectors.Count > 0 ? " " : string.Empty) + ctx.F("Out.Capture.AppIds", string.Join(", ", appIds))
                  : string.Empty) +
              (includeChildren ? ctx.T("Out.Capture.IncludeChildren") : string.Empty) +
              (excludeSelectors.Count > 0
                  ? " " + ctx.F("Out.Capture.ExcludeApps", string.Join(", ", excludeSelectors))
                  : string.Empty) +
              (excludeAppIds.Count > 0
                  ? " " + ctx.F("Out.Capture.ExcludeAppIds", string.Join(", ", excludeAppIds))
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

        // --scope-file：抓包进程内轮询目标文件，内容变化即热更新后续判定范围（不重启抓包、不改已有包与序号）。
        CancellationTokenSource? watchCts = null;
        Task? watcher = null;
        if (scopeFile is { Length: > 0 })
        {
            watchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            watcher = WatchScopeFileAsync(ctx, scopeFile, watchCts.Token);
        }

        Result<CaptureResultDto> captureResult;
        try
        {
            captureResult = await _start.ExecuteAsync(request, OnPacket, ct).ConfigureAwait(false);
        }
        finally
        {
            if (watcher is not null && watchCts is not null)
            {
                await watchCts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await watcher.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }

                watchCts.Dispose();
            }
        }

        var result = captureResult;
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

    /// <summary>去空白并按顺序去重的身份/选择器列表。</summary>
    private static List<string> NormalizeIds(IReadOnlyList<string?> values)
    {
        var ids = new List<string>();
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var trimmed = value.Trim();
            if (!ids.Contains(trimmed, StringComparer.Ordinal))
            {
                ids.Add(trimmed);
            }
        }

        return ids;
    }

    /// <summary>
    /// 轮询目标文件（1 秒间隔）：内容变化时按 capture 应用选项热更新目标集合；
    /// 文件缺失/解析失败/更新失败只写 stderr 并保留当前范围，不影响抓包主流程。
    /// </summary>
    private async Task WatchScopeFileAsync(CliContext ctx, string path, CancellationToken ct)
    {
        var last = string.Empty;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            string content;
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                content = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Error.WriteLine(ctx.F("Out.Capture.ScopeFileReadFailed", ex.Message));
                continue;
            }

            if (string.Equals(content, last, StringComparison.Ordinal))
            {
                continue;
            }

            last = content;
            await ApplyScopeFileAsync(ctx, content, ct).ConfigureAwait(false);
        }
    }

    /// <summary>把目标文件内容按 capture 选项解析并提交热更新（只读取应用相关选项，其余忽略）。</summary>
    private async Task ApplyScopeFileAsync(CliContext ctx, string content, CancellationToken ct)
    {
        if (_updateTargets is null)
        {
            ctx.Error.WriteLine(ctx.T("Out.Capture.ScopeUpdateUnavailable"));
            return;
        }

        var tokens = TokenizeScopeFile(content);
        if (tokens.Count == 0)
        {
            ctx.Error.WriteLine(ctx.T("Out.Capture.ScopeFileEmpty"));
            return;
        }

        var outcome = CliParser.Parse(["capture", .. tokens], CliCatalog.Commands, CliCatalog.GlobalOptions);
        if (outcome.Invocation is not { } scope)
        {
            ctx.Error.WriteLine(ctx.T("Out.Capture.ScopeFileInvalid"));
            return;
        }

        var apps = scope.GetAll("--app").Where(value => value is not null).Select(value => value!).ToList();
        var appIds = NormalizeIds(scope.GetAll("--app-id"));
        if (apps.Count == 0 && appIds.Count == 0)
        {
            ctx.Error.WriteLine(ctx.T("Out.Capture.ScopeFileInvalid"));
            return;
        }

        var excludes = scope.GetAll("--exclude-app").Where(value => value is not null).Select(value => value!).ToList();
        var excludeIds = NormalizeIds(scope.GetAll("--exclude-app-id"));
        if (await LatestSessionIdAsync(ct).ConfigureAwait(false) is not { } sessionId)
        {
            ctx.Error.WriteLine(ctx.T("Out.Capture.ScopeSessionUnknown"));
            return;
        }

        var update = await _updateTargets.ExecuteAsync(
            new UpdateCaptureTargetsCommand(
                SessionId: sessionId,
                Selectors: apps.Count == 0 ? null : apps,
                AppIds: appIds.Count == 0 ? null : appIds,
                ExcludeSelectors: excludes.Count == 0 ? null : excludes,
                ExcludeAppIds: excludeIds.Count == 0 ? null : excludeIds,
                IncludeChildren: scope.Flag("--children")),
            ct).ConfigureAwait(false);
        if (!update.IsSuccess || update.Value is null)
        {
            ctx.Error.WriteLine(ctx.F("Out.Capture.ScopeUpdateFailed", update.Error?.Message ?? string.Empty));
            return;
        }

        ctx.Error.WriteLine(ctx.F("Out.Capture.ScopeUpdated", update.Value.Scope.Targets.Count));
    }

    /// <summary>抓包进程内没有会话 ID：从会话列表取最新一条（抓包开始即已建会话）。</summary>
    private async Task<long?> LatestSessionIdAsync(CancellationToken ct)
    {
        if (_listSessions is null)
        {
            return null;
        }

        var sessions = await _listSessions.ExecuteAsync(ct).ConfigureAwait(false);
        return sessions.IsSuccess && sessions.Value is { Count: > 0 } list ? list.Max(session => session.Id) : null;
    }

    /// <summary>目标文件词法：忽略空行与整行 <c>#</c> 注释，双引号内保留空白（含空格的路径）。</summary>
    internal static List<string> TokenizeScopeFile(string content)
    {
        var text = new StringBuilder(content.Length);
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(line);
        }

        var tokens = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var ch in text.ToString())
        {
            if (ch == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (!quoted && char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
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
