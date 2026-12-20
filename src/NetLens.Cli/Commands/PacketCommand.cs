namespace NetLens.Cli.Commands;

using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>packet &lt;packetId&gt;</c>：展示单包协议树与专家信息。</summary>
internal sealed class PacketCommand
{
    private readonly GetPacketDetailUseCase _useCase;

    public PacketCommand(GetPacketDetailUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var packetId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "packetId"));
        }

        var result = await _useCase.ExecuteAsync(packetId, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        PacketDetailPrinter.Print(ctx, result.Value!);
        return 0;
    }
}
