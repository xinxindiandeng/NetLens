namespace NetLens.Modules.Rules;

using System.Net;
using System.Net.Sockets;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 最小发送器：UDP 数据报与 TCP 连接发送（按 <see cref="SendPlan.RepeatCount"/> / <see cref="SendPlan.Interval"/> 循环）。
/// <see cref="SendTransport.Raw"/> 原始帧注入需驱动/提权后端，返回 <see cref="ErrorKind.Unsupported"/>。
/// </summary>
public sealed class PacketSender : IPacketSender
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(5);
    private readonly IClock _clock;

    /// <summary>构造发送器。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public PacketSender(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <inheritdoc />
    public async Task<Result<SendResult>> SendAsync(SendPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Validate(plan) is { } validationError)
        {
            return Result<SendResult>.Failure(validationError);
        }

        if (plan.Transport == SendTransport.Raw)
        {
            return Result<SendResult>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "sender.raw_unsupported",
                "原始帧注入（Raw）尚未实现：需要驱动/提权后端。",
                "请改用 Udp 或 Tcp 发送。"));
        }

        ct.ThrowIfCancellationRequested();
        var startedAt = _clock.UtcNow;
        var sent = 0;
        var failed = 0;
        long bytes = 0;
        ErrorInfo? lastError = null;
        var stoppedOnError = false;

        for (var index = 0; index < plan.RepeatCount; index++)
        {
            ct.ThrowIfCancellationRequested();
            var attempt = plan.Transport == SendTransport.Udp
                ? await TrySendUdpAsync(plan, ct).ConfigureAwait(false)
                : await TrySendTcpAsync(plan, ct).ConfigureAwait(false);
            if (attempt.Error is null)
            {
                sent++;
                bytes += plan.Payload.Length;
            }
            else
            {
                failed++;
                lastError = attempt.Error;
                if (plan.StopOnError)
                {
                    stoppedOnError = true;
                    break;
                }
            }

            if (index + 1 < plan.RepeatCount && plan.Interval > TimeSpan.Zero)
            {
                await Task.Delay(plan.Interval, ct).ConfigureAwait(false);
            }
        }

        var finishedAt = _clock.UtcNow;
        return Result<SendResult>.Success(new SendResult(
            plan.Id,
            plan.Transport,
            sent,
            failed,
            bytes,
            finishedAt - startedAt,
            stoppedOnError,
            finishedAt,
            lastError));
    }

    private static ErrorInfo? Validate(SendPlan plan)
    {
        if (plan.RepeatCount is < 1 or > 1000)
        {
            return new ErrorInfo(ErrorKind.Validation, "sender.invalid_repeat_count", $"发送次数非法：{plan.RepeatCount}（应在 1–1000）。");
        }

        if (plan.Interval < TimeSpan.Zero)
        {
            return new ErrorInfo(ErrorKind.Validation, "sender.invalid_interval", "发送间隔不能为负。");
        }

        if (plan.Target.Address is null || plan.Target.Port is < 1 or > 65535)
        {
            return new ErrorInfo(ErrorKind.Validation, "sender.invalid_target", $"目标端点非法：{plan.Target.Port}（端口应在 1–65535）。");
        }

        if (plan.Source.Port is < 0 or > 65535)
        {
            return new ErrorInfo(ErrorKind.Validation, "sender.invalid_source", $"源端口非法：{plan.Source.Port}（应在 0–65535）。");
        }

        if (plan.Payload is null)
        {
            return new ErrorInfo(ErrorKind.Validation, "sender.invalid_payload", "发送载荷不能为空引用。");
        }

        return null;
    }

    private static async Task<(bool Success, ErrorInfo? Error)> TrySendUdpAsync(SendPlan plan, CancellationToken ct)
    {
        try
        {
            using var socket = new Socket(plan.Target.Address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            var needsBind = plan.Source.Port != 0
                || (plan.Source.Address is not null
                    && !plan.Source.Address.Equals(IPAddress.Any)
                    && !plan.Source.Address.Equals(IPAddress.IPv6Any));
            if (needsBind)
            {
                var source = plan.Source.Address
                    ?? (plan.Target.Address.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any);
                if (source.AddressFamily != plan.Target.Address.AddressFamily)
                {
                    return (false, new ErrorInfo(ErrorKind.Validation, "sender.address_family_mismatch", "源地址与目标地址族不一致。"));
                }

                socket.Bind(new IPEndPoint(source, plan.Source.Port));
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(OperationTimeout);
            var target = new IPEndPoint(plan.Target.Address, plan.Target.Port);
            await socket.SendToAsync(plan.Payload, SocketFlags.None, target, timeout.Token).ConfigureAwait(false);
            return (true, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, new ErrorInfo(ErrorKind.Timeout, "sender.udp_timeout", "UDP 发送超时。", Retryable: true));
        }
        catch (SocketException ex)
        {
            return (false, new ErrorInfo(ErrorKind.Network, "sender.network_error", $"UDP 发送失败：{ex.SocketErrorCode}。"));
        }
        catch (ArgumentException ex)
        {
            return (false, new ErrorInfo(ErrorKind.Validation, "sender.invalid_endpoint", ex.Message));
        }
    }

    private static async Task<(bool Success, ErrorInfo? Error)> TrySendTcpAsync(SendPlan plan, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient(plan.Target.Address.AddressFamily);
            if (plan.Source.Port != 0)
            {
                var source = plan.Source.Address
                    ?? (plan.Target.Address.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any);
                if (source.AddressFamily != plan.Target.Address.AddressFamily)
                {
                    return (false, new ErrorInfo(ErrorKind.Validation, "sender.address_family_mismatch", "源地址与目标地址族不一致。"));
                }

                client.Client.Bind(new IPEndPoint(source, plan.Source.Port));
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(OperationTimeout);
            await client.ConnectAsync(plan.Target.Address, plan.Target.Port, timeout.Token).ConfigureAwait(false);
            client.NoDelay = true;
            var stream = client.GetStream();
            if (plan.Payload.Length > 0)
            {
                await stream.WriteAsync(plan.Payload, timeout.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            }

            try
            {
                client.Client.Shutdown(SocketShutdown.Send);
            }
            catch (SocketException)
            {
                // 对端已关闭接收方向：数据已写入，不影响本次发送成功。
            }
            catch (ObjectDisposedException)
            {
                // 连接已释放：忽略。
            }

            return (true, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, new ErrorInfo(ErrorKind.Timeout, "sender.tcp_timeout", "TCP 连接或发送超时。", Retryable: true));
        }
        catch (SocketException ex)
        {
            return (false, new ErrorInfo(ErrorKind.Network, "sender.network_error", $"TCP 发送失败：{ex.SocketErrorCode}。"));
        }
        catch (IOException ex)
        {
            return (false, new ErrorInfo(ErrorKind.Network, "sender.tcp_io_error", $"TCP 发送失败：{ex.Message}"));
        }
        catch (ArgumentException ex)
        {
            return (false, new ErrorInfo(ErrorKind.Validation, "sender.invalid_endpoint", ex.Message));
        }
    }
}
