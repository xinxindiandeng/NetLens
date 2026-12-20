namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;

/// <summary>命令 <c>search &lt;sessionId&gt; &lt;text&gt;</c>：在会话内搜索包负载、整包字节或协议字段。</summary>
internal sealed class SearchCommand
{
    private readonly SearchTrafficUseCase _useCase;

    public SearchCommand(SearchTrafficUseCase useCase) => _useCase = useCase;

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId"));
        }

        if (!TryParseMode(invocation.GetOption("--mode"), out var mode))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "--mode", "substring, word, regex, hex, field"));
        }

        if (!TryParseScope(invocation.GetOption("--scope"), out var scope))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "--scope", "payload, packet, all"));
        }

        var max = 10000;
        if (invocation.GetOption("--max") is { } maxText && (!CliNumbers.TryInt(maxText, out max) || max <= 0))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--max"));
        }

        long? after = null;
        if (invocation.GetOption("--after") is { } afterText)
        {
            if (!CliNumbers.TryLong(afterText, out var parsedAfter) || parsedAfter < 0)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.NonNegativeIntegerOption", "--after"));
            }

            after = parsedAfter;
        }

        var command = new SearchTrafficCommand(
            sessionId,
            invocation.Positionals[1],
            mode,
            invocation.Flag("--case"),
            scope,
            invocation.GetOption("--proto"),
            invocation.GetOption("--filter"),
            invocation.GetOption("--field"),
            max,
            after);
        var result = await _useCase.ExecuteAsync(command, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        Print(ctx, result.Value!);
        return 0;
    }

    private static bool TryParseMode(string? text, out SearchMode mode)
    {
        mode = SearchMode.Substring;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "substring":
                mode = SearchMode.Substring;
                return true;
            case "word":
            case "wholeword":
                mode = SearchMode.WholeWord;
                return true;
            case "regex":
                mode = SearchMode.Regex;
                return true;
            case "hex":
                mode = SearchMode.HexBytes;
                return true;
            case "field":
                mode = SearchMode.ExactField;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseScope(string? text, out SearchScope scope)
    {
        scope = SearchScope.Payload;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "payload":
                scope = SearchScope.Payload;
                return true;
            case "packet":
                scope = SearchScope.PacketBytes;
                return true;
            case "all":
                scope = SearchScope.All;
                return true;
            default:
                return false;
        }
    }

    private static void Print(CliContext ctx, SearchResultDto result)
    {
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.PacketId"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Sequence"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.FlowId"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Location"))
            .AddColumn(ctx.T("Hdr.Offset"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Length"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Snippet"));
        foreach (var hit in result.Hits)
        {
            table.AddRow(
                hit.PacketId.ToString(CultureInfo.InvariantCulture),
                hit.Sequence.ToString(CultureInfo.InvariantCulture),
                hit.FlowId?.ToString(CultureInfo.InvariantCulture) ?? "-",
                hit.Location,
                hit.Offset.ToString(CultureInfo.InvariantCulture),
                hit.Length.ToString(CultureInfo.InvariantCulture),
                hit.Snippet);
        }

        table.Print(ctx.Output);
        var footer = ctx.F("Out.Search.Footer", result.Count);
        if (result.Truncated)
        {
            footer += ctx.T("Out.Search.Truncated");
        }

        ctx.Output.WriteLine(footer);
    }
}
