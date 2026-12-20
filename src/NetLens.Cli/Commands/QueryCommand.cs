namespace NetLens.Cli.Commands;

using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>show &lt;sessionId&gt; [--limit N] [--after seq] [--filter 表达式]</c>：分页列出会话内包。</summary>
internal sealed class QueryCommand
{
    private readonly QueryPacketsUseCase _useCase;

    public QueryCommand(QueryPacketsUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId"));
        }

        var limit = 50;
        if (invocation.GetOption("--limit") is { } limitText && (!CliNumbers.TryInt(limitText, out limit) || limit <= 0))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--limit"));
        }

        long? after = null;
        if (invocation.GetOption("--after") is { } afterText)
        {
            if (!CliNumbers.TryLong(afterText, out var afterValue) || afterValue < 0)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.NonNegativeIntegerOption", "--after"));
            }

            after = afterValue;
        }

        var result = await _useCase.ExecuteAsync(sessionId, after, limit, invocation.GetOption("--filter"), ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        PacketTable.Print(ctx, result.Value!);
        return 0;
    }
}
