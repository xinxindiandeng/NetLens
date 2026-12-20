namespace NetLens.Cli.Commands;

using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Models;
using NetLens.Services.Follow;

/// <summary>命令 <c>follow &lt;sessionId&gt; &lt;flowId&gt; [--hex] [--max N] [--dir forward|reverse]</c>：追踪流（TCP 重组 / UDP 数据报）。</summary>
internal sealed class FollowCommand
{
    private const int DefaultMaxBytes = 1024 * 1024;

    private readonly FollowFlowUseCase _useCase;

    public FollowCommand(FollowFlowUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var sessionId) ||
            !CliNumbers.TryLong(invocation.Positionals[1], out var flowId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "sessionId / flowId"));
        }

        var max = DefaultMaxBytes;
        if (invocation.GetOption("--max") is { } maxText && (!CliNumbers.TryInt(maxText, out max) || max <= 0))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--max"));
        }

        if (!TryParseDirection(invocation.GetOption("--dir"), out var only))
        {
            return CliOutput.Usage(ctx, ctx.T("Out.Follow.BadDir"));
        }

        var options = new FollowOptions(only, invocation.Flag("--hex"), max);
        var result = await _useCase.ExecuteAsync(sessionId, flowId, options, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        ctx.Output.Write(result.Value!.Text);
        return 0;
    }

    private static bool TryParseDirection(string? text, out FlowDirection? direction)
    {
        direction = null;
        if (text is null)
        {
            return true;
        }

        switch (text.ToLowerInvariant())
        {
            case "forward" or "f" or "a":
                direction = FlowDirection.Forward;
                return true;
            case "reverse" or "r" or "b":
                direction = FlowDirection.Reverse;
                return true;
            default:
                return false;
        }
    }
}
