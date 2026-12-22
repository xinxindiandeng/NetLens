namespace NetLens.Services.Data;

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;
using NetLens.Modules.Storage;
using NetLens.Services.Query;

/// <summary>内置包数据格式摘要。</summary>
/// <param name="FormatId">格式标识。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="FileExtension">扩展名（含点）。</param>
/// <param name="CanRead">是否支持读取。</param>
/// <param name="CanWrite">是否支持保存。</param>
/// <param name="Owner">归属（内置为 <c>builtin</c>）。</param>
/// <param name="Description">说明。</param>
public sealed record PacketFormatInfo(
    string FormatId,
    string DisplayName,
    string FileExtension,
    bool CanRead,
    bool CanWrite,
    string Owner,
    string Description);

/// <summary>包数据读取选项。</summary>
/// <param name="MaxPacketBytes">单包最大字节数（超出截断，默认 256 KB）。</param>
/// <param name="ContinueOnError">遇到坏项是否跳过并继续（内置读取器暂不支持逐项恢复，保留语义位）。</param>
/// <param name="MaxPackets">最多读取包数（0 不限）。</param>
/// <param name="PerItemBudget">单项时间预算（预留，内置读取器未强制）。</param>
public sealed record PacketFormatReadOptions(
    int MaxPacketBytes = 262144,
    bool ContinueOnError = true,
    int MaxPackets = 0,
    TimeSpan? PerItemBudget = null);

/// <summary>保存包数据请求（§14.3）。</summary>
/// <param name="FormatId">目标格式标识。</param>
/// <param name="SessionId">会话 ID。</param>
/// <param name="PacketIds">可选包子集（为空表示整会话）。</param>
/// <param name="ExchangeIds">可选事务子集（仅 HAR）。</param>
/// <param name="IncludeNotes">是否携带备注（当前内置格式不支持，置 true 返回 Unsupported）。</param>
/// <param name="DecryptApplicationLayer">是否携带解密视图（当前内置格式不支持，置 true 返回 Unsupported）。</param>
public sealed record PacketSaveRequest(
    string FormatId,
    long SessionId,
    IReadOnlyList<long>? PacketIds = null,
    IReadOnlyList<long>? ExchangeIds = null,
    bool IncludeNotes = false,
    bool DecryptApplicationLayer = false);

/// <summary>保存包数据结果。</summary>
/// <param name="FormatId">实际格式。</param>
/// <param name="PacketCount">写入的记录数（包子集/整会话包数；HAR 为事务数）。</param>
/// <param name="BytesWritten">写入字节数。</param>
/// <param name="Elapsed">耗时。</param>
/// <param name="Skipped">因不存在而跳过的记录数。</param>
public sealed record PacketDataSaveResult(
    string FormatId,
    int PacketCount,
    long BytesWritten,
    TimeSpan Elapsed,
    int Skipped);

/// <summary>
/// 包数据服务（主文档 §5 / §14.3）：内置包数据格式探测、读取（归一为 <see cref="RawPacket"/>）与保存编排；
/// 不创建会话、不跑分析、不直接写 SQLite；当前内置写格式为 pcapng / HAR / JSON / CSV，读格式为 pcap / pcapng / HAR。
/// </summary>
public sealed class PacketDataService
{
    private readonly PacketFormatInfo[] _formats =
    [
        new("pcapng", "PCAP Next Generation", ".pcapng", true, true, "builtin", "完整抓包会话（保留原始帧与时间戳）"),
        new("pcap", "PCAP", ".pcap", true, false, "builtin", "经典 pcap 读取（保存请选 pcapng）"),
        new("har", "HAR 1.2", ".har", true, true, "builtin", "HTTP 事务（读取重建为回放帧，支持事务子集保存）"),
        new("json", "结构化 JSON", ".json", false, true, "builtin", "包列表与元数据（仅保存）"),
        new("csv", "CSV 包列表", ".csv", false, true, "builtin", "包列表（仅保存）"),
    ];

    private readonly ISessionStore _store;
    private readonly TrafficQueryService? _query;
    private readonly IClock _clock;

    /// <summary>构造包数据服务。</summary>
    /// <param name="store">会话存储（读取包子集/计数/校验会话存在）。</param>
    /// <param name="query">事务查询服务（HAR 保存需要；未提供时 HAR 保存返回 Unsupported）。</param>
    /// <param name="clock">时钟（耗时统计）。</param>
    public PacketDataService(ISessionStore store, TrafficQueryService? query = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _query = query;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>列出内置包数据格式。</summary>
    public IReadOnlyList<PacketFormatInfo> ListFormats() => _formats;

    /// <summary>按文件头探测格式（pcap / pcapng / har）；无法识别返回 <c>null</c>。流不可寻址时读完头部不回退。</summary>
    /// <param name="input">输入流（建议可寻址，探测后位置恢复原处）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> DetectFormatAsync(Stream input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var position = input.CanSeek ? input.Position : 0;
        var header = new byte[4096];
        var read = await input.ReadAsync(header.AsMemory(), ct).ConfigureAwait(false);
        if (input.CanSeek)
        {
            input.Position = position;
        }

        if (read < 4)
        {
            return null;
        }

        var span = header.AsSpan(0, read);
        using (var magicStream = new MemoryStream(header, 0, read, writable: false))
        {
            var detected = CaptureFileReader.Detect(magicStream);
            if (detected == ImportFormat.Pcap)
            {
                return KnownReadable("pcap");
            }

            if (detected == ImportFormat.PcapNg)
            {
                return KnownReadable("pcapng");
            }
        }

        var start = 0;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
        {
            start = 3;
        }

        while (start < span.Length && span[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            start++;
        }

        if (start < span.Length && span[start] == (byte)'{')
        {
            var text = Encoding.UTF8.GetString(span[start..]);
            if (text.Contains("\"log\"", StringComparison.Ordinal) || text.Contains("\"entries\"", StringComparison.Ordinal))
            {
                return KnownReadable("har");
            }
        }

        return null;
    }

    /// <summary>按指定格式读取包数据并归一为原始包（超长按选项截断，达到上限即停止）。</summary>
    /// <param name="formatId">格式标识（pcap / pcapng / har）。</param>
    /// <param name="input">输入流。</param>
    /// <param name="options">读取选项（空用默认）。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<RawPacket> ReadAsync(
        string formatId,
        Stream input,
        PacketFormatReadOptions? options,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var id = NormalizeFormat(formatId);
        var formatInfo = _formats.FirstOrDefault(item => item.FormatId == id);
        if (formatInfo is null || !formatInfo.CanRead)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "packet.data.format_unsupported", $"格式不支持读取：{formatId}。"));
        }

        var effective = options ?? new PacketFormatReadOptions();
        var maxBytes = effective.MaxPacketBytes <= 0 ? 262144 : effective.MaxPacketBytes;
        var maxPackets = Math.Max(effective.MaxPackets, 0);
        var read = 0;

        if (id == "har")
        {
            HarImportResult imported;
            try
            {
                imported = await HarImporter.ImportAsync(input, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "packet.data.invalid_har", $"HAR 数据无效：{ex.Message}"), ex);
            }

            foreach (var packet in HarReplayEncoder.BuildPackets(imported.Entries))
            {
                ct.ThrowIfCancellationRequested();
                if (maxPackets > 0 && read >= maxPackets)
                {
                    yield break;
                }

                read++;
                yield return Truncate(packet, maxBytes);
            }

            yield break;
        }

        var format = id == "pcap" ? ImportFormat.Pcap : ImportFormat.PcapNg;
        foreach (var packet in CaptureFileReader.Read(input, format))
        {
            ct.ThrowIfCancellationRequested();
            if (maxPackets > 0 && read >= maxPackets)
            {
                yield break;
            }

            read++;
            yield return Truncate(packet, maxBytes);
        }
    }

    /// <summary>
    /// 保存会话/包子集/事务子集到输出流；格式/选项不支持返回 <see cref="ErrorKind.Unsupported"/>，会话不存在返回 NotFound。
    /// 输出流由调用方负责生命周期；失败时可能已写入部分内容，路径原子替换由用例负责。
    /// </summary>
    /// <param name="request">保存请求。</param>
    /// <param name="output">目标输出流。</param>
    /// <param name="progress">可选进度（写入字节数）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<PacketDataSaveResult>> SaveAsync(
        PacketSaveRequest request,
        Stream output,
        IProgress<long>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        if (request.SessionId <= 0)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Validation, "packet.data.invalid_session", $"会话 ID 非法：{request.SessionId}。"));
        }

        var formatId = NormalizeFormat(request.FormatId);
        var format = _formats.FirstOrDefault(item => item.FormatId == formatId);
        if (format is null || !format.CanWrite)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.format_unsupported", $"格式不支持保存：{request.FormatId}。"));
        }

        if (request.IncludeNotes)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.notes_unsupported", "当前内置保存格式不支持携带备注。"));
        }

        if (request.DecryptApplicationLayer)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.decrypt_unsupported", "当前内置保存格式不支持解密应用层视图。"));
        }

        var session = await _store.GetSessionAsync(request.SessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.NotFound, "packet.data.session_not_found", $"会话不存在：{request.SessionId}。"));
        }

        if (formatId == "har")
        {
            if (request.PacketIds is { Count: > 0 })
            {
                return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.har_packet_subset_unsupported", "HAR 按事务导出，不支持按包子集保存。"));
            }

            if (_query is null)
            {
                return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.har_unavailable", "未配置事务查询服务，无法保存 HAR。"));
            }
        }
        else if (request.ExchangeIds is { Count: > 0 })
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "packet.data.exchange_subset_unsupported", $"格式 {formatId} 不支持按事务子集保存。"));
        }

        var started = _clock.UtcNow;
        progress?.Report(0);
        try
        {
            var counting = new CountingStream(output);
            var count = 0;
            var skipped = 0;
            switch (formatId)
            {
                case "har":
                    var exchanges = new List<Exchange>();
                    var wanted = request.ExchangeIds is { Count: > 0 } ids ? new HashSet<long>(ids) : null;
                    await foreach (var exchange in _query!.QueryExchangesAsync(new ExchangeQuery(request.SessionId), ct).ConfigureAwait(false))
                    {
                        if (wanted is null || wanted.Contains(exchange.Id))
                        {
                            exchanges.Add(exchange);
                        }
                    }

                    if (wanted is not null)
                    {
                        skipped = Math.Max(0, wanted.Count - exchanges.Count);
                    }

                    await HarExporter.ExportAsync(exchanges, counting, null, ct).ConfigureAwait(false);
                    await counting.FlushAsync(ct).ConfigureAwait(false);
                    count = exchanges.Count;
                    break;
                case "pcapng":
                    (count, skipped) = await CountPacketsAsync(request.SessionId, request.PacketIds, ct).ConfigureAwait(false);
                    await new PcapngWriter(_store).ExportAsync(
                        new ExportRequest(request.SessionId, ExportFormat.PcapNg, request.PacketIds),
                        counting,
                        ct).ConfigureAwait(false);
                    await counting.FlushAsync(ct).ConfigureAwait(false);
                    break;
                case "json":
                    (count, skipped) = await CountPacketsAsync(request.SessionId, request.PacketIds, ct).ConfigureAwait(false);
                    await new JsonExporter(_store).ExportAsync(
                        new ExportRequest(request.SessionId, ExportFormat.Json, request.PacketIds),
                        counting,
                        ct).ConfigureAwait(false);
                    await counting.FlushAsync(ct).ConfigureAwait(false);
                    break;
                default:
                    (count, skipped) = await CountPacketsAsync(request.SessionId, request.PacketIds, ct).ConfigureAwait(false);
                    await new CsvExporter(_store).ExportAsync(
                        new ExportRequest(request.SessionId, ExportFormat.Csv, request.PacketIds),
                        counting,
                        ct).ConfigureAwait(false);
                    await counting.FlushAsync(ct).ConfigureAwait(false);
                    break;
            }

            progress?.Report(counting.BytesWritten);
            return Result<PacketDataSaveResult>.Success(new PacketDataSaveResult(
                formatId,
                count,
                counting.BytesWritten,
                _clock.UtcNow - started,
                skipped));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or NotSupportedException)
        {
            return Result<PacketDataSaveResult>.Failure(new ErrorInfo(
                ErrorKind.Storage,
                "packet.data.write_failed",
                $"保存包数据失败：{ex.Message}"));
        }
    }

    private string? KnownReadable(string formatId) =>
        _formats.Any(item => item.FormatId == formatId && item.CanRead) ? formatId : null;

    private async Task<(int Count, int Skipped)> CountPacketsAsync(long sessionId, IReadOnlyList<long>? packetIds, CancellationToken ct)
    {
        if (packetIds is not { Count: > 0 })
        {
            return (await _store.CountPacketsAsync(sessionId, ct).ConfigureAwait(false), 0);
        }

        var count = 0;
        foreach (var id in packetIds)
        {
            if (await _store.GetPacketAsync(id, ct).ConfigureAwait(false) is not null)
            {
                count++;
            }
        }

        return (count, Math.Max(0, packetIds.Count - count));
    }

    private static RawPacket Truncate(RawPacket packet, int maxBytes) =>
        packet.Data.Length <= maxBytes
            ? packet
            : packet with { Data = packet.Data[..maxBytes], OriginalLength = packet.EffectiveOriginalLength };

    private static string NormalizeFormat(string? formatId) =>
        string.IsNullOrWhiteSpace(formatId) ? string.Empty : formatId.Trim().ToLowerInvariant();

    /// <summary>只统计写入字节数的透传流包装（不关闭底层流）。</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        private long _written;

        public long BytesWritten => Interlocked.Read(ref _written);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Interlocked.Add(ref _written, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            Interlocked.Add(ref _written, buffer.Length);
        }

        public override void WriteByte(byte value)
        {
            inner.WriteByte(value);
            Interlocked.Increment(ref _written);
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _written, count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _written, buffer.Length);
        }
    }
}
