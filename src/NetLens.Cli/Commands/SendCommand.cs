namespace NetLens.Cli.Commands;

using System.Text;
using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;
using NetLens.Services.Replay;

/// <summary>
/// 命令 <c>send</c>：按 TCP/UDP 向目标主机发送任意载荷（十六进制或 UTF-8 文本），
/// 用于「改包后封包并验证」：打印发送回执（成功/失败次数、字节数、耗时），失败走结构化错误。
/// </summary>
internal sealed class SendCommand
{
    private const int MaxRepeat = 1000;
    private const int MaxIntervalMs = 600_000;

    private readonly SendPacketsUseCase _useCase;
    private readonly ReplayService _replay;

    public SendCommand(SendPacketsUseCase useCase, ReplayService replay)
    {
        ArgumentNullException.ThrowIfNull(useCase);
        ArgumentNullException.ThrowIfNull(replay);
        _useCase = useCase;
        _replay = replay;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var transport = invocation.GetOption("--transport") ?? "tcp";
        if (!string.Equals(transport, "tcp", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(transport, "udp", StringComparison.OrdinalIgnoreCase))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "--transport", "tcp | udp"));
        }

        if (invocation.GetOption("--host") is not { Length: > 0 } host)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiredOption", "--host"));
        }

        if (!CliNumbers.TryInt(invocation.GetOption("--port"), out var port) || port is < 1 or > 65535)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--port", 1, 65535));
        }

        var dataHex = invocation.GetOption("--data-hex");
        var dataText = invocation.GetOption("--data");
        if (dataHex is not null && dataText is not null)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.Conflict", "--data-hex", "--data"));
        }

        var payloadHex = dataHex ?? (dataText is null ? null : Convert.ToHexString(Encoding.UTF8.GetBytes(dataText)));
        if (string.IsNullOrWhiteSpace(payloadHex))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiredOption", "--data-hex | --data"));
        }

        var repeat = 1;
        if (invocation.GetOption("--repeat") is { } repeatText &&
            (!CliNumbers.TryInt(repeatText, out repeat) || repeat is < 1 or > MaxRepeat))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--repeat", 1, MaxRepeat));
        }

        var intervalMs = 0;
        if (invocation.GetOption("--interval") is { } intervalText &&
            (!CliNumbers.TryInt(intervalText, out intervalMs) || intervalMs is < 0 or > MaxIntervalMs))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--interval", 0, MaxIntervalMs));
        }

        if (invocation.Flag("--read-response"))
        {
            return await SendAndReadAsync(ctx, transport, host, port, payloadHex, ct).ConfigureAwait(false);
        }

        var result = await _useCase.SendAsync(
            new SendPacketCommand(transport, host, port, payloadHex, repeat, intervalMs),
            ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var dto = result.Value!;
        ctx.Output.WriteLine(ctx.F("Out.Send.Done", dto.SentCount, dto.FailedCount, dto.BytesSent, dto.ElapsedMs));
        if (!string.IsNullOrWhiteSpace(dto.Error))
        {
            ctx.Output.WriteLine(ctx.F("Out.Send.Error", dto.Error));
        }

        return dto.FailedCount == 0 ? 0 : 1;
    }

    /// <summary>改包验证：原始字节写入目标并回读响应（仅明文 TCP HTTP）。</summary>
    private async Task<int> SendAndReadAsync(
        CliContext ctx,
        string transport,
        string host,
        int port,
        string payloadHex,
        CancellationToken ct)
    {
        if (!string.Equals(transport, "tcp", StringComparison.OrdinalIgnoreCase))
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.Conflict", "--read-response", "--transport " + transport));
        }

        byte[] payload;
        try
        {
            payload = Convert.FromHexString(new string(payloadHex.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()));
        }
        catch (FormatException)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.HexOption", "--data-hex"));
        }

        var (send, response) = await _replay.ExchangeRawAsync(host, port, payload, ct).ConfigureAwait(false);
        if (!send.IsSuccess)
        {
            return CliOutput.Fail(ctx, send.Error!);
        }

        ctx.Output.WriteLine(ctx.F("Out.Send.SentBytes", send.BytesSent));
        if (response is null)
        {
            ctx.Output.WriteLine(ctx.F("Out.Send.NoResponse"));
            return 0;
        }

        ctx.Output.WriteLine(ctx.F(
            "Out.Send.Response",
            response.StatusCode,
            response.ReasonPhrase ?? string.Empty,
            response.BodyBytes,
            response.Truncated ? ctx.T("Out.Send.Truncated") : string.Empty));
        foreach (var header in response.Headers)
        {
            ctx.Output.WriteLine($"  {header.Key}: {header.Value}");
        }

        if (!string.IsNullOrWhiteSpace(response.BodyPreview))
        {
            ctx.Output.WriteLine(response.BodyPreview);
        }

        return 0;
    }
}
