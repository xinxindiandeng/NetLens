namespace NetLens.Services.Exporting;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Session;

/// <summary>导出请求（格式 + 会话 + 输出路径 + 可选格式选项）。</summary>
public sealed record SessionExportRequest(
    ExportFormat Format,
    long SessionId,
    string OutputPath,
    HarExportOptions? HarOptions = null,
    CurlExportOptions? CurlOptions = null,
    MarkdownReportOptions? MarkdownOptions = null);

/// <summary>导出结果（绝对路径、实际字节数与耗时）。</summary>
public sealed record ExportOutcome(
    long SessionId,
    ExportFormat Format,
    string OutputPath,
    long Bytes,
    TimeSpan Elapsed);

/// <summary>可导出格式描述（供界面/CLI 列出导出器）。</summary>
public sealed record ExporterInfo(
    ExportFormat Format,
    string Id,
    string DisplayName,
    string Extension,
    string Description);

/// <summary>
/// 导出服务（主文档 §5 定义）：会话导出编排 + 导出器清单。
/// 负责格式/会话/路径校验、格式化（pcapng / HAR / JSON / CSV / curl / Markdown）与耗时统计；
/// 具体原子写与序列化委托给 <see cref="SessionService"/> 的既有导出入口，不重复实现。
/// </summary>
public sealed class ExportService
{
    private readonly ExporterInfo[] _exporters =
    [
        new(ExportFormat.PcapNg, "pcapng", "pcapng", ".pcapng", "完整抓包会话（保留原始帧与时间戳）"),
        new(ExportFormat.Har, "har", "HAR 1.2", ".har", "HTTP 事务（按 TCP 重组拼装请求/响应）"),
        new(ExportFormat.Json, "json", "结构化 JSON", ".json", "会话包列表与元数据（按序号顺序）"),
        new(ExportFormat.Csv, "csv", "CSV 包列表", ".csv", "包列表（含方向/结论/归属列）"),
        new(ExportFormat.Curl, "curl", "curl 脚本", ".sh", "HTTP 事务转 curl 命令（敏感头脱敏，可直接执行）"),
        new(ExportFormat.Markdown, "markdown", "Markdown 报告", ".md", "会话概览与逐事务请求/响应摘要"),
    ];

    private readonly SessionService _sessions;
    private readonly IClock _clock;

    /// <summary>构造导出服务。</summary>
    /// <param name="sessions">会话服务（复用其原子写导出实现）。</param>
    /// <param name="clock">时钟（统计导出耗时）。</param>
    public ExportService(SessionService sessions, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        _sessions = sessions;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>列出支持的导出格式。</summary>
    public IReadOnlyList<ExporterInfo> ListExporters() => _exporters;

    /// <summary>按请求导出会话；校验失败返回 <see cref="ErrorKind.Validation"/> / <see cref="ErrorKind.Unsupported"/>，不抛可预期异常。</summary>
    /// <param name="request">导出请求。</param>
    /// <param name="progress">可选进度（0 / 100）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<ExportOutcome>> ExportAsync(SessionExportRequest request, IProgress<int>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SessionId <= 0)
        {
            return Result<ExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.export.invalid_session", $"会话 ID 非法：{request.SessionId}。"));
        }

        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            return Result<ExportOutcome>.Failure(new ErrorInfo(ErrorKind.Validation, "app.export.empty_path", "导出路径不能为空。"));
        }

        if (request.Format is not (ExportFormat.PcapNg or ExportFormat.Har or ExportFormat.Json or ExportFormat.Csv or ExportFormat.Curl or ExportFormat.Markdown))
        {
            return Result<ExportOutcome>.Failure(new ErrorInfo(ErrorKind.Unsupported, "app.export.unsupported_format", $"不支持的导出格式：{request.Format}。"));
        }

        progress?.Report(0);
        var started = _clock.UtcNow;
        await WriteAsync(request, ct).ConfigureAwait(false);
        var fullPath = Path.GetFullPath(request.OutputPath);
        var bytes = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
        progress?.Report(100);
        return Result<ExportOutcome>.Success(new ExportOutcome(request.SessionId, request.Format, fullPath, bytes, _clock.UtcNow - started));
    }

    private Task WriteAsync(SessionExportRequest request, CancellationToken ct) =>
        request.Format switch
        {
            ExportFormat.Har => _sessions.ExportHarAsync(request.SessionId, request.OutputPath, request.HarOptions, ct),
            ExportFormat.Json => _sessions.ExportJsonAsync(request.SessionId, request.OutputPath, ct),
            ExportFormat.Csv => _sessions.ExportCsvAsync(request.SessionId, request.OutputPath, ct),
            ExportFormat.Curl => _sessions.ExportCurlAsync(request.SessionId, request.OutputPath, request.CurlOptions, ct),
            ExportFormat.Markdown => _sessions.ExportMarkdownAsync(request.SessionId, request.OutputPath, request.MarkdownOptions, ct),
            _ => _sessions.ExportPcapngAsync(request.SessionId, request.OutputPath, ct),
        };
}
