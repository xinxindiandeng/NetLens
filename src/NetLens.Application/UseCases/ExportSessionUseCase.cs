namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Session;

/// <summary>用例：将会话导出为 pcapng 或 HAR 文件。</summary>
public sealed class ExportSessionUseCase
{
    private readonly SessionService _sessions;
    private readonly UseCaseRunner _runner;

    /// <summary>构造导出用例。</summary>
    public ExportSessionUseCase(SessionService sessions, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(runner);
        _sessions = sessions;
        _runner = runner;
    }

    /// <summary>执行导出（默认 pcapng）；返回输出文件绝对路径与实际字节数。</summary>
    public Task<Result<ExportResultDto>> ExecuteAsync(long sessionId, string outputPath, CancellationToken ct) =>
        ExecuteAsync(sessionId, outputPath, ExportFormat.PcapNg, null, ct);

    /// <summary>按指定格式执行导出（pcapng / HAR / JSON / CSV）；返回输出文件绝对路径与实际字节数。</summary>
    public Task<Result<ExportResultDto>> ExecuteAsync(
        long sessionId,
        string outputPath,
        ExportFormat format,
        HarExportOptions? options,
        CancellationToken ct) =>
        _runner.RunAsync(
            "export-session",
            async token =>
            {
                var validation = Validate(sessionId, outputPath, format);
                if (validation is not null)
                {
                    return Result<ExportResultDto>.Failure(validation);
                }

                await WriteAsync(sessionId, outputPath, format, options, token).ConfigureAwait(false);
                var fullPath = Path.GetFullPath(outputPath);
                var bytes = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
                return Result<ExportResultDto>.Success(new ExportResultDto(sessionId, format, fullPath, bytes));
            },
            ct);

    private static ErrorInfo? Validate(long sessionId, string outputPath, ExportFormat format)
    {
        if (sessionId <= 0)
        {
            return new ErrorInfo(ErrorKind.Validation, "app.export.invalid_session", $"会话 ID 非法：{sessionId}。");
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return new ErrorInfo(ErrorKind.Validation, "app.export.empty_path", "导出路径不能为空。");
        }

        if (format is not (ExportFormat.PcapNg or ExportFormat.Har or ExportFormat.Json or ExportFormat.Csv))
        {
            return new ErrorInfo(ErrorKind.Unsupported, "app.export.unsupported_format", $"不支持的导出格式：{format}。");
        }

        return null;
    }

    private Task WriteAsync(long sessionId, string outputPath, ExportFormat format, HarExportOptions? options, CancellationToken ct) =>
        format switch
        {
            ExportFormat.Har => _sessions.ExportHarAsync(sessionId, outputPath, options, ct),
            ExportFormat.Json => _sessions.ExportJsonAsync(sessionId, outputPath, ct),
            ExportFormat.Csv => _sessions.ExportCsvAsync(sessionId, outputPath, ct),
            _ => _sessions.ExportPcapngAsync(sessionId, outputPath, ct),
        };
}
