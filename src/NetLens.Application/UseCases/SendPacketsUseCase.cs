namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Replay;

/// <summary>发送数据包命令（TCP / UDP；目标主机可为 IP 或域名）。</summary>
/// <param name="Transport">传输（tcp / udp）。</param>
/// <param name="Host">目标主机。</param>
/// <param name="Port">目标端口。</param>
/// <param name="PayloadHex">载荷 Hex。</param>
/// <param name="RepeatCount">发送次数（1–1000）。</param>
/// <param name="IntervalMs">发送间隔（毫秒，0–600000）。</param>
public sealed record SendPacketCommand(
    string Transport,
    string Host,
    int Port,
    string PayloadHex,
    int RepeatCount = 1,
    int IntervalMs = 0);

/// <summary>用例：发送 TCP / UDP 数据包（§6.1 表尾 <c>SendPacketsUseCase</c>）；校验、解析与发送委托 <see cref="ComposerService"/>。</summary>
public sealed class SendPacketsUseCase
{
    private readonly ComposerService _composer;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="composer">发送器服务。</param>
    /// <param name="runner">用例执行器。</param>
    public SendPacketsUseCase(ComposerService composer, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(runner);
        _composer = composer;
        _runner = runner;
    }

    /// <summary>发送数据包；参数非法 / 解析失败 / 发送失败返回结构化失败（不抛异常）。</summary>
    /// <param name="command">发送命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<SendResultDto>> SendAsync(SendPacketCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "send-packets",
            async token =>
            {
                var transport = ParseTransport(command.Transport);
                var request = new ComposerSendRequest(transport, command.Host ?? string.Empty, command.Port, command.PayloadHex ?? string.Empty, command.RepeatCount, command.IntervalMs);
                var result = await _composer.SendAsync(request, token).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    return Result<SendResultDto>.Failure(result.Error!);
                }

                var receipt = result.Value!;
                return Result<SendResultDto>.Success(new SendResultDto(
                    receipt.SentCount,
                    receipt.FailedCount,
                    receipt.BytesSent,
                    receipt.Elapsed.TotalMilliseconds,
                    receipt.StoppedOnError,
                    receipt.Error?.Message));
            },
            ct);
    }

    private static SendTransport ParseTransport(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "composer.invalid_transport", "传输类型不能为空（TCP 或 UDP）。"));
        }

        if (!Enum.TryParse<SendTransport>(text.Trim(), ignoreCase: true, out var transport) || !Enum.IsDefined(transport))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "composer.invalid_transport", $"不支持的传输类型：{text}。"));
        }

        return transport;
    }
}
