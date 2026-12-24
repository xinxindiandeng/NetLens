namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Exporting;

/// <summary>用例：将会话导出为 pcapng / HAR / JSON / CSV / curl / Markdown 文件（经 <see cref="ExportService"/> 编排）。</summary>
public sealed class ExportSessionUseCase
{
    private readonly ExportService _export;
    private readonly UseCaseRunner _runner;

    /// <summary>构造导出用例。</summary>
    public ExportSessionUseCase(ExportService export, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(runner);
        _export = export;
        _runner = runner;
    }

    /// <summary>执行导出（默认 pcapng）；返回输出文件绝对路径与实际字节数。</summary>
    public Task<Result<ExportResultDto>> ExecuteAsync(long sessionId, string outputPath, CancellationToken ct) =>
        ExecuteAsync(sessionId, outputPath, ExportFormat.PcapNg, null, ct);

    /// <summary>
    /// 按指定格式执行导出（pcapng / HAR / JSON / CSV / curl / Markdown）；返回输出文件绝对路径与实际字节数。
    /// <paramref name="options"/> 对 HAR 直接生效，对 curl / Markdown 映射为「是否含正文」与正文展示上限（Markdown 缺省用 4 KiB）。
    /// </summary>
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
                var result = await _export
                    .ExportAsync(BuildRequest(sessionId, outputPath, format, options), null, token)
                    .ConfigureAwait(false);
                return result.IsSuccess
                    ? Result<ExportResultDto>.Success(new ExportResultDto(
                        result.Value!.SessionId,
                        result.Value.Format,
                        result.Value.OutputPath,
                        result.Value.Bytes))
                    : Result<ExportResultDto>.Failure(result.Error!);
            },
            ct);

    private static SessionExportRequest BuildRequest(long sessionId, string outputPath, ExportFormat format, HarExportOptions? options) =>
        format switch
        {
            ExportFormat.Curl => new SessionExportRequest(
                format,
                sessionId,
                outputPath,
                CurlOptions: new CurlExportOptions(IncludeHeaders: true, IncludeBody: options?.IncludeBodies ?? true)),
            ExportFormat.Markdown => new SessionExportRequest(
                format,
                sessionId,
                outputPath,
                MarkdownOptions: new MarkdownReportOptions(
                    IncludeHeaders: true,
                    IncludeBody: options?.IncludeBodies ?? true,
                    MaxBodyBytes: options?.MaxBodyBytes ?? MarkdownReportOptions.DefaultMaxBodyBytes)),
            _ => new SessionExportRequest(format, sessionId, outputPath, options),
        };
}
