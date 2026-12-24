namespace NetLens.Cli.Commands;

using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>packet &lt;packetId&gt;</c>：展示单包协议树与专家信息；带 <c>--export</c> 时导出该包传输层载荷。</summary>
internal sealed class PacketCommand
{
    private readonly GetPacketDetailUseCase _useCase;
    private readonly ExportPayloadUseCase _exportPayload;

    public PacketCommand(GetPacketDetailUseCase useCase, ExportPayloadUseCase exportPayload)
    {
        ArgumentNullException.ThrowIfNull(useCase);
        ArgumentNullException.ThrowIfNull(exportPayload);
        _useCase = useCase;
        _exportPayload = exportPayload;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!CliNumbers.TryLong(invocation.Positionals[0], out var packetId))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.IntegerOption", "packetId"));
        }

        if (invocation.GetOption("--export") is { } outputPath)
        {
            if (!PayloadFormatOption.TryParse(invocation.GetOption("--format"), out var format))
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "--format", PayloadFormatOption.Choices));
            }

            var exported = await _exportPayload.ExecutePacketAsync(packetId, format, outputPath, ct).ConfigureAwait(false);
            if (!exported.IsSuccess)
            {
                return CliOutput.Fail(ctx, exported.Error!);
            }

            var dto = exported.Value!;
            ctx.Output.WriteLine(ctx.F("Out.Payload.PacketDone", dto.TargetId, dto.PayloadBytes, dto.Format, dto.OutputPath, dto.FileBytes));
            return 0;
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
