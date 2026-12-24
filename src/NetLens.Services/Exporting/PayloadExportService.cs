namespace NetLens.Services.Exporting;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Binary;
using NetLens.Services.Follow;

/// <summary>载荷导出结果（目标、方向、格式、绝对路径、载荷字节数与文件字节数）。</summary>
public sealed record PayloadExportOutcome(
    PayloadExportTarget Target,
    long TargetId,
    FlowDirection? Direction,
    PayloadExportFormat Format,
    string OutputPath,
    int PayloadBytes,
    long FileBytes);

/// <summary>
/// 载荷导出服务（主文档 §4.8 <c>TextPayloadExporter</c> 的服务层编排）：从会话库读取单包传输层载荷
/// （<see cref="PacketBinaryViewService"/>，按 64 KB 窗口分页取全）或流单方向重组载荷（<see cref="FollowStreamService"/>），
/// 经 <see cref="TextPayloadExporter"/> 格式化后以「临时文件 + 原子替换」写盘；输入非法/来源不可用/空载荷返回结构化错误。
/// </summary>
public sealed class PayloadExportService
{
    /// <summary>单次导出的载荷上限（16 MB，避免异常大流占用内存）。</summary>
    public const int MaxPayloadBytes = 16 * 1024 * 1024;

    private const string Category = "NetLens.Services.Exporting.PayloadExportService";

    private readonly PacketBinaryViewService _binary;
    private readonly FollowStreamService _follow;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造载荷导出服务。</summary>
    /// <param name="binary">包字节视图服务（读取单包传输层载荷）。</param>
    /// <param name="follow">追踪流服务（读取流单方向重组载荷）。</param>
    /// <param name="log">日志接收器。</param>
    /// <param name="clock">时钟。</param>
    public PayloadExportService(PacketBinaryViewService binary, FollowStreamService follow, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(follow);
        _binary = binary;
        _follow = follow;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>导出单包的传输层载荷（去掉链路/IP/传输头之后的 TCP/UDP 载荷）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="format">载荷导出格式。</param>
    /// <param name="outputPath">输出文件路径（目录不存在时创建）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<PayloadExportOutcome>> ExportPacketAsync(long packetId, PayloadExportFormat format, string outputPath, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.invalid_packet", $"包 ID 非法：{packetId}。"));
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.empty_path", "导出路径不能为空。"));
        }

        using var buffer = new MemoryStream();
        var offset = 0;
        while (true)
        {
            var window = await _binary.GetWindowAsync(packetId, ByteViewSource.TransportPayload, offset, PacketBinaryViewService.MaxWindowBytes, ct).ConfigureAwait(false);
            if (!window.IsSuccess)
            {
                return Result<PayloadExportOutcome>.Failure(window.Error!);
            }

            var value = window.Value!;
            if (value.Unavailable)
            {
                return Result<PayloadExportOutcome>.Failure(new ErrorInfo(
                    ErrorKind.Unsupported,
                    "app.payload.unavailable",
                    $"包 #{packetId} 的传输层载荷不可用：{value.SourceNote ?? "来源不可用"}。"));
            }

            if (value.Bytes.Length > 0)
            {
                if (buffer.Length + value.Bytes.Length > MaxPayloadBytes)
                {
                    return Result<PayloadExportOutcome>.Failure(new ErrorInfo(
                        ErrorKind.Unsupported,
                        "app.payload.too_large",
                        $"包 #{packetId} 的载荷超过单次导出上限 {MaxPayloadBytes} 字节。"));
                }

                buffer.Write(value.Bytes);
            }

            if (!value.Truncated || value.Bytes.Length == 0)
            {
                break;
            }

            offset += value.Bytes.Length;
        }

        var payload = buffer.ToArray();
        if (payload.Length == 0)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "app.payload.empty",
                $"包 #{packetId} 没有可导出的传输层载荷（例如纯 ACK/SYN 或非 IP 包）。"));
        }

        return await WriteAtomicAsync(PayloadExportTarget.Packet, packetId, null, null, null, format, payload, outputPath, ct).ConfigureAwait(false);
    }

    /// <summary>导出指定流单方向的重组载荷（TCP 重组字节 / UDP 数据报载荷顺序拼接）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="flowId">流 ID。</param>
    /// <param name="direction">方向（正向 / 反向）。</param>
    /// <param name="maxBytes">该方向最多保留的载荷字节数（≤0 或超过 <see cref="MaxPayloadBytes"/> 时按上限夹取）。</param>
    /// <param name="format">载荷导出格式。</param>
    /// <param name="outputPath">输出文件路径（目录不存在时创建）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<PayloadExportOutcome>> ExportFlowAsync(
        long sessionId,
        long flowId,
        FlowDirection direction,
        int maxBytes,
        PayloadExportFormat format,
        string outputPath,
        CancellationToken ct)
    {
        if (sessionId <= 0)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.invalid_session", $"会话 ID 非法：{sessionId}。"));
        }

        if (flowId <= 0)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.invalid_flow", $"流 ID 非法：{flowId}。"));
        }

        if (maxBytes <= 0)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.invalid_max", $"最大载荷字节数必须为正数：{maxBytes}。"));
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.payload.empty_path", "导出路径不能为空。"));
        }

        FlowPayloadResult payload;
        try
        {
            payload = await _follow.GetPayloadAsync(sessionId, flowId, direction, Math.Min(maxBytes, MaxPayloadBytes), ct).ConfigureAwait(false);
        }
        catch (NetLensException ex)
        {
            return Result<PayloadExportOutcome>.Failure(ex.Error);
        }

        if (payload.Bytes.IsEmpty)
        {
            return Result<PayloadExportOutcome>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "app.payload.empty",
                $"流 #{flowId} {DirectionLabel(direction)}方向没有可导出的载荷字节。"));
        }

        return await WriteAtomicAsync(PayloadExportTarget.Flow, flowId, sessionId, flowId, direction, format, payload.Bytes.ToArray(), outputPath, ct).ConfigureAwait(false);
    }

    private async Task<Result<PayloadExportOutcome>> WriteAtomicAsync(
        PayloadExportTarget target,
        long targetId,
        long? sessionId,
        long? flowId,
        FlowDirection? direction,
        PayloadExportFormat format,
        byte[] payload,
        string outputPath,
        CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        var tempPath = fullPath + ".tmp";
        try
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                await TextPayloadExporter.ExportAsync(payload, stream, format, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            var fileBytes = new FileInfo(fullPath).Length;
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                Category,
                LogEvents.PacketDataSaved,
                $"导出{TargetLabel(target)} {targetId} 载荷完成：{payload.Length} B → {FormatLabel(format)}（文件 {fileBytes} B）",
                SessionId: sessionId,
                FlowId: flowId,
                PacketId: target == PayloadExportTarget.Packet ? targetId : null));
            return Result<PayloadExportOutcome>.Success(new PayloadExportOutcome(target, targetId, direction, format, fullPath, payload.Length, fileBytes));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(tempPath);
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Error,
                Category,
                LogEvents.PacketDataWriteFailed,
                $"导出{TargetLabel(target)} {targetId} 载荷失败：{ex.Message}",
                ex,
                SessionId: sessionId,
                FlowId: flowId,
                PacketId: target == PayloadExportTarget.Packet ? targetId : null));
            return Result<PayloadExportOutcome>.Failure(ErrorClassifier.Classify(ex, "app", "export-payload", false));
        }
    }

    private static string TargetLabel(PayloadExportTarget target) => target == PayloadExportTarget.Packet ? "包" : "流";

    private static string DirectionLabel(FlowDirection direction) => direction == FlowDirection.Forward ? "正向" : "反向";

    private static string FormatLabel(PayloadExportFormat format) => format switch
    {
        PayloadExportFormat.Hex => "hex",
        PayloadExportFormat.Base64 => "base64",
        PayloadExportFormat.Raw => "raw",
        PayloadExportFormat.Text => "text",
        _ => format.ToString(),
    };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 清理临时文件失败不覆盖原始错误。
        }
    }
}
