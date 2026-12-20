namespace NetLens.Cli.Commands;

using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>import &lt;file&gt; [--name &lt;name&gt;] [--show] [--limit N] [--filter 表达式] [--detail 包ID] [--export &lt;out.pcapng&gt;]</c>。</summary>
/// <remarks>会话写入 SQLite 会话库（默认 <c>%LOCALAPPDATA%/NetLens/netlens.db</c>），后续 list/show/packet/export 可跨进程访问。</remarks>
internal sealed class ImportCommand
{
    private readonly ImportCaptureFileUseCase _import;
    private readonly QueryPacketsUseCase _query;
    private readonly GetPacketDetailUseCase _detail;
    private readonly ExportSessionUseCase _export;

    public ImportCommand(
        ImportCaptureFileUseCase import,
        QueryPacketsUseCase query,
        GetPacketDetailUseCase detail,
        ExportSessionUseCase export)
    {
        _import = import;
        _query = query;
        _detail = detail;
        _export = export;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var result = await _import.ExecuteAsync(invocation.Positionals[0], invocation.GetOption("--name"), ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        PrintSummary(ctx, result.Value!);
        return await PrintOptionalViewsAsync(ctx, invocation, result.Value!.SessionId, ct).ConfigureAwait(false);
    }

    private async Task<int> PrintOptionalViewsAsync(CliContext ctx, CliInvocation invocation, long sessionId, CancellationToken ct)
    {
        if (invocation.Flag("--show"))
        {
            var limit = 20;
            if (invocation.GetOption("--limit") is { } limitText && (!CliNumbers.TryInt(limitText, out limit) || limit <= 0))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--limit"));
            }

            var page = await _query.ExecuteAsync(sessionId, null, limit, invocation.GetOption("--filter"), ct).ConfigureAwait(false);
            if (!page.IsSuccess)
            {
                return CliOutput.Fail(ctx, page.Error!);
            }

            PacketTable.Print(ctx, page.Value!);
        }

        if (invocation.GetOption("--detail") is { } detailText)
        {
            if (!CliNumbers.TryLong(detailText, out var packetId))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "--detail"));
            }

            var detail = await _detail.ExecuteAsync(packetId, ct).ConfigureAwait(false);
            if (!detail.IsSuccess)
            {
                return CliOutput.Fail(ctx, detail.Error!);
            }

            PacketDetailPrinter.Print(ctx, detail.Value!);
        }

        if (invocation.GetOption("--export") is { } exportPath)
        {
            var exported = await _export.ExecuteAsync(sessionId, exportPath, ct).ConfigureAwait(false);
            if (!exported.IsSuccess)
            {
                return CliOutput.Fail(ctx, exported.Error!);
            }

            ctx.Output.WriteLine(ctx.F("Out.Export.Done", exported.Value!.OutputPath, exported.Value!.ByteCount, exported.Value!.Format));
        }

        return 0;
    }

    private static void PrintSummary(CliContext ctx, ImportResultDto dto)
    {
        ctx.Output.WriteLine(ctx.F("Out.Import.Done", dto.SessionId, dto.Name));
        ctx.Output.WriteLine(ctx.F("Out.Import.ModeLine", dto.Mode, dto.SourceKind, dto.SourceFile));
        ctx.Output.WriteLine(ctx.F("Out.Import.StatsLine", dto.PacketCount, dto.ByteCount));
    }
}
