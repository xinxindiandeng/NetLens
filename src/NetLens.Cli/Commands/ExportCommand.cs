namespace NetLens.Cli.Commands;

using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;

/// <summary>命令 <c>export &lt;sessionId&gt; &lt;output&gt;</c>：导出会话为 pcapng / HAR / JSON / CSV / curl / Markdown（格式可由扩展名或 <c>--format</c> 指定）。</summary>
internal sealed class ExportCommand
{
    private const int DefaultMaxBodyBytes = 16 * 1024 * 1024;

    private readonly ExportSessionUseCase _useCase;

    public ExportCommand(ExportSessionUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId"));
        }

        var outputPath = invocation.Positionals[1];
        if (!TryResolveFormat(invocation.GetOption("--format"), outputPath, out var format))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "--format", "pcapng, har, json, csv, curl, md"));
        }

        var defaultMaxBody = format == ExportFormat.Markdown ? MarkdownReportOptions.DefaultMaxBodyBytes : DefaultMaxBodyBytes;
        if (!TryResolveMaxBody(invocation.GetOption("--max-body"), defaultMaxBody, out var maxBody))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--max-body"));
        }

        var options = new HarExportOptions(IncludeBodies: !invocation.Flag("--no-bodies"), MaxBodyBytes: maxBody);
        var result = await _useCase.ExecuteAsync(sessionId, outputPath, format, options, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var dto = result.Value!;
        ctx.Output.WriteLine(ctx.F("Out.Export.SessionDone", dto.SessionId, dto.OutputPath, dto.ByteCount, dto.Format));
        return 0;
    }

    private static bool TryResolveFormat(string? explicitFormat, string outputPath, out ExportFormat format)
    {
        format = ResolveFormatByExtension(outputPath);
        if (string.IsNullOrWhiteSpace(explicitFormat))
        {
            return true;
        }

        switch (explicitFormat.Trim().ToLowerInvariant())
        {
            case "pcapng":
                format = ExportFormat.PcapNg;
                return true;
            case "har":
                format = ExportFormat.Har;
                return true;
            case "json":
                format = ExportFormat.Json;
                return true;
            case "csv":
                format = ExportFormat.Csv;
                return true;
            case "curl":
                format = ExportFormat.Curl;
                return true;
            case "md" or "markdown":
                format = ExportFormat.Markdown;
                return true;
            default:
                return false;
        }
    }

    private static ExportFormat ResolveFormatByExtension(string outputPath)
    {
        if (outputPath.EndsWith(".har", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFormat.Har;
        }

        if (outputPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFormat.Json;
        }

        if (outputPath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFormat.Csv;
        }

        if (outputPath.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFormat.Curl;
        }

        if (outputPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            || outputPath.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFormat.Markdown;
        }

        return ExportFormat.PcapNg;
    }

    private static bool TryResolveMaxBody(string? text, int defaultMaxBodyBytes, out int maxBodyBytes)
    {
        maxBodyBytes = defaultMaxBodyBytes;
        if (text is null)
        {
            return true;
        }

        return CliNumbers.TryInt(text, out maxBodyBytes) && maxBodyBytes > 0;
    }
}
