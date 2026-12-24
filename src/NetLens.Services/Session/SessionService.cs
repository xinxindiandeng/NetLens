namespace NetLens.Services.Session;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Services.Capture;
using NetLens.Services.Query;

/// <summary>会话服务：会话生命周期、离线导入与导出（写入口唯一）。</summary>
public sealed class SessionService
{
    private readonly ISessionStore _store;
    private readonly CaptureService _capture;
    private readonly IExporter _exporter;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly TrafficQueryService? _query;

    /// <summary>构造会话服务。</summary>
    /// <param name="store">会话存储。</param>
    /// <param name="capture">抓包服务（导入入口）。</param>
    /// <param name="exporter">pcapng 导出器。</param>
    /// <param name="log">日志接收器。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="query">事务查询服务（HAR 导出时重放拼装 HTTP 事务；未提供时 HAR 导出返回不可用）。</param>
    public SessionService(
        ISessionStore store,
        CaptureService capture,
        IExporter exporter,
        ILogSink? log = null,
        IClock? clock = null,
        TrafficQueryService? query = null)
    {
        _store = store;
        _capture = capture;
        _exporter = exporter;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _query = query;
    }

    /// <summary>列出全部会话。</summary>
    public ValueTask<IReadOnlyList<SessionInfo>> ListAsync(CancellationToken ct) => _store.ListSessionsAsync(ct);

    /// <summary>获取会话元数据。</summary>
    public ValueTask<SessionInfo?> GetAsync(long sessionId, CancellationToken ct) => _store.GetSessionAsync(sessionId, ct);

    /// <summary>导入离线抓包文件（pcap/pcapng/HAR 自动识别）并创建会话。</summary>
    /// <remarks>
    /// HAR（<c>.har</c> 扩展名或以 <c>{</c> 开头的 UTF-8 JSON）经 <see cref="HarImporter"/> 解析、<see cref="HarReplayEncoder"/>
    /// 重建为 TCP/HTTP 帧后通过 <see cref="ReplayPacketSource"/> 走统一处理管线，因此列表/事务/搜索/导出等查询链路完全一致；
    /// pcap/pcapng 仍由离线文件源读取。
    /// </remarks>
    public async Task<CaptureSessionHandle> ImportAsync(string filePath, string? sessionName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "session.import.empty_path", "导入路径不能为空。"));
        }

        var fullPath = Path.GetFullPath(filePath);
        var plan = new CaptureSessionPlan(
            CaptureMode.FileImport,
            CaptureSourceKind.File,
            new CaptureOpenOptions(FilePath: fullPath),
            string.IsNullOrWhiteSpace(sessionName) ? Path.GetFileName(fullPath) : sessionName.Trim(),
            fullPath);
        if (File.Exists(fullPath) && await LooksLikeHarAsync(fullPath, ct).ConfigureAwait(false))
        {
            return await ImportHarAsync(fullPath, plan, ct).ConfigureAwait(false);
        }

        return await _capture.StartAsync(plan, ct).ConfigureAwait(false);
    }

    private static async Task<bool> LooksLikeHarAsync(string fullPath, CancellationToken ct)
    {
        // 只看前 512 字节：跳过 UTF-8 BOM 与空白后以 '{' 开头即视为 HAR（pcap/pcapng 魔数均为非文本字节）。
        if (string.Equals(Path.GetExtension(fullPath), ".har", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var buffer = new byte[512];
            await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            var span = buffer.AsSpan(0, read);
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
            {
                span = span[3..];
            }

            foreach (var value in span)
            {
                if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                {
                    continue;
                }

                return value == (byte)'{';
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 读取失败留给文件源给出统一的只读/权限错误。
        }

        return false;
    }

    private async Task<CaptureSessionHandle> ImportHarAsync(string fullPath, CaptureSessionPlan plan, CancellationToken ct)
    {
        HarImportResult parsed;
        try
        {
            await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
            parsed = await HarImporter.ImportAsync(stream, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            throw new NetLensException(
                new ErrorInfo(ErrorKind.Validation, "session.import.invalid_har", $"HAR 文件无效：{ex.Message}", Hint: "请确认文件为 HAR 1.2（log.entries 数组）且 JSON 语法正确。"),
                ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Permission, "session.import.read_failed", "无法读取导入文件。", Hint: "请检查文件权限或是否被其他程序占用。"), ex);
        }

        if (parsed.Entries.Count == 0)
        {
            var detail = parsed.Warnings.Count > 0 ? $"{parsed.Warnings[0]}（共跳过 {parsed.Warnings.Count} 条）" : "entries 为空";
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "session.import.empty_har", $"HAR 中没有可回放的 HTTP 事务：{detail}。"));
        }

        var packets = HarReplayEncoder.BuildPackets(parsed.Entries);
        var source = new ReplayPacketSource(packets);
        return await _capture.StartWithSourceAsync(plan, source, ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为结构化 JSON（按 Sequence 顺序；先写临时文件再原子替换）。</summary>
    public async Task ExportJsonAsync(long sessionId, string outputPath, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        var exporter = new JsonExporter(_store);
        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 为 JSON 完成：{session.PacketCount} 包",
            (stream, token) => exporter.ExportAsync(new ExportRequest(session.Id, ExportFormat.Json), stream, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为 CSV 包列表（按 Sequence 顺序，含归属列；先写临时文件再原子替换）。</summary>
    public async Task ExportCsvAsync(long sessionId, string outputPath, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        var exporter = new CsvExporter(_store);
        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 为 CSV 完成：{session.PacketCount} 包",
            (stream, token) => exporter.ExportAsync(new ExportRequest(session.Id, ExportFormat.Csv), stream, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为 pcapng（先写临时文件再原子替换，失败不覆盖目标）。</summary>
    public async Task ExportPcapngAsync(long sessionId, string outputPath, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 完成：{session.PacketCount} 包",
            (stream, token) => _exporter.ExportAsync(new ExportRequest(session.Id, ExportFormat.PcapNg), stream, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为 HAR 1.2（按需重放拼装 HTTP 事务；先写临时文件再原子替换）。</summary>
    public async Task ExportHarAsync(long sessionId, string outputPath, HarExportOptions? options, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        var exchanges = await LoadExchangesAsync(
            session,
            "session.export.har_unavailable",
            "未配置事务查询服务，无法导出 HAR。",
            ct).ConfigureAwait(false);

        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 为 HAR 完成：{exchanges.Count} 条事务",
            (stream, token) => HarExporter.ExportAsync(exchanges, stream, options, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为 curl 脚本（逐条 HTTP 事务生成命令、敏感头脱敏；先写临时文件再原子替换）。</summary>
    public async Task ExportCurlAsync(long sessionId, string outputPath, CurlExportOptions? options, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        var exchanges = await LoadExchangesAsync(
            session,
            "session.export.curl_unavailable",
            "未配置事务查询服务，无法导出 curl 脚本。",
            ct).ConfigureAwait(false);

        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 为 curl 脚本完成：{exchanges.Count} 条事务",
            (stream, token) => CurlExporter.ExportAsync(exchanges, stream, options, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    /// <summary>导出会话为 Markdown 报告（概览 + 事务表 + 逐事务明细；先写临时文件再原子替换）。</summary>
    public async Task ExportMarkdownAsync(long sessionId, string outputPath, MarkdownReportOptions? options, CancellationToken ct)
    {
        var session = await RequireSessionAsync(sessionId, ct).ConfigureAwait(false);
        var exchanges = await LoadExchangesAsync(
            session,
            "session.export.markdown_unavailable",
            "未配置事务查询服务，无法导出 Markdown 报告。",
            ct).ConfigureAwait(false);
        var generatedAt = _clock.UtcNow;

        await ExportAtomicAsync(
            session,
            outputPath,
            $"导出会话 {sessionId} 为 Markdown 报告完成：{exchanges.Count} 条事务",
            (stream, token) => MarkdownReportExporter.ExportAsync(exchanges, stream, options, session, generatedAt, token).AsTask(),
            ct).ConfigureAwait(false);
    }

    private async Task<List<Exchange>> LoadExchangesAsync(SessionInfo session, string unavailableCode, string unavailableMessage, CancellationToken ct)
    {
        if (_query is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, unavailableCode, unavailableMessage));
        }

        var exchanges = new List<Exchange>();
        await foreach (var exchange in _query.QueryExchangesAsync(new ExchangeQuery(session.Id, MaxLimit: int.MaxValue), ct).ConfigureAwait(false))
        {
            exchanges.Add(exchange);
        }

        return exchanges;
    }

    private async Task<SessionInfo> RequireSessionAsync(long sessionId, CancellationToken ct)
    {
        var session = await _store.GetSessionAsync(sessionId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "session.not_found", $"会话不存在：{sessionId}。"));
        return session;
    }

    private async Task ExportAtomicAsync(
        SessionInfo session,
        string outputPath,
        string summary,
        Func<Stream, CancellationToken, Task> write,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "session.export.empty_path", "导出路径不能为空。"));
        }

        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                await write(stream, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, "NetLens.Services.Session.SessionService", LogEvents.PacketDataSaved, summary, SessionId: session.Id));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(tempPath);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, "NetLens.Services.Session.SessionService", LogEvents.PacketDataWriteFailed, $"导出会话失败：{ex.Message}", ex, SessionId: session.Id));
            throw new NetLensException(ErrorClassifier.Classify(ex, "session", "export", false), ex);
        }
    }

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
