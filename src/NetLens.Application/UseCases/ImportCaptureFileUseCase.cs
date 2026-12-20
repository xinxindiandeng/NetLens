namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Primitives;
using NetLens.Services.Session;

/// <summary>用例：导入离线抓包文件并创建会话（pcap/pcapng 自动识别）。</summary>
public sealed class ImportCaptureFileUseCase
{
    private readonly SessionService _sessions;
    private readonly UseCaseRunner _runner;

    /// <summary>构造导入用例。</summary>
    public ImportCaptureFileUseCase(SessionService sessions, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(runner);
        _sessions = sessions;
        _runner = runner;
    }

    /// <summary>执行导入；路径为空或文件不可读时返回结构化失败。</summary>
    public Task<Result<ImportResultDto>> ExecuteAsync(string filePath, string? sessionName, CancellationToken ct) =>
        _runner.RunAsync(
            "import",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    return Result<ImportResultDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.import.empty_path", "导入路径不能为空。"));
                }

                var handle = await _sessions.ImportAsync(filePath, sessionName, token).ConfigureAwait(false);
                var info = await _sessions.GetAsync(handle.SessionId, token).ConfigureAwait(false);
                var dto = new ImportResultDto(
                    handle.SessionId,
                    handle.Name,
                    handle.Mode,
                    handle.SourceKind,
                    info?.PacketCount ?? 0,
                    info?.ByteCount ?? 0,
                    info?.SourceFile);
                return Result<ImportResultDto>.Success(dto);
            },
            ct);
}
