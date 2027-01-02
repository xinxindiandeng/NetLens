namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Replay;

/// <summary>保存发送方案命令（空 Id 新建，同 Id 覆盖）。</summary>
/// <param name="Scheme">发送方案。</param>
public sealed record SaveSenderSchemeCommand(SenderSchemeDto Scheme);

/// <summary>删除发送方案命令。</summary>
/// <param name="Id">方案标识。</param>
public sealed record DeleteSenderSchemeCommand(string Id);

/// <summary>导入发送方案命令。</summary>
/// <param name="Json">方案 JSON 文本（与 <c>config/composer-schemes.json</c> 同格式）。</param>
public sealed record ImportSenderSchemesCommand(string Json);

/// <summary>用例：发送方案列出、保存与删除（§6.1 表尾 <c>ManageSenderSchemesUseCase</c>）。</summary>
public sealed class ManageSenderSchemesUseCase
{
    private readonly ComposerService _composer;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="composer">发送器服务（方案存储与校验）。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageSenderSchemesUseCase(ComposerService composer, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(runner);
        _composer = composer;
        _runner = runner;
    }

    /// <summary>列出全部发送方案。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<SenderSchemeDto>>> ListAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-sender-schemes",
            token =>
            {
                token.ThrowIfCancellationRequested();
                IReadOnlyList<SenderSchemeDto> list = [.. _composer.ListSchemes().Select(ToDto)];
                return Task.FromResult(Result<IReadOnlyList<SenderSchemeDto>>.Success(list));
            },
            ct);

    /// <summary>保存发送方案；名称 / 传输 / 目标 / 载荷 / 次数 / 间隔非法返回校验失败。</summary>
    /// <param name="command">保存命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<SenderSchemeDto>> SaveAsync(SaveSenderSchemeCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "save-sender-scheme",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var dto = command.Scheme
                    ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "composer.invalid_scheme", "发送方案不能为空。"));
                var scheme = new SenderScheme(
                    dto.Id ?? string.Empty,
                    dto.Name ?? string.Empty,
                    ParseTransport(dto.Transport),
                    dto.Host ?? string.Empty,
                    dto.Port,
                    dto.PayloadHex ?? string.Empty,
                    dto.RepeatCount,
                    dto.IntervalMs);
                return Task.FromResult(Result<SenderSchemeDto>.Success(ToDto(_composer.SaveScheme(scheme))));
            },
            ct);
    }

    /// <summary>删除发送方案；不存在返回成功且值为 <c>false</c>。</summary>
    /// <param name="command">删除命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> DeleteAsync(DeleteSenderSchemeCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "delete-sender-scheme",
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Result<bool>.Success(_composer.DeleteScheme(command.Id)));
            },
            ct);
    }

    /// <summary>导出全部发送方案为 JSON 文本（与方案文件同格式，可直接回灌导入）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<string>> ExportJsonAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "export-sender-schemes",
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Result<string>.Success(_composer.ExportSchemesJson()));
            },
            ct);

    /// <summary>导入发送方案（整批校验后保存）；JSON 非法 / 条目非法返回结构化失败，不写入任何方案。</summary>
    /// <param name="command">导入命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<int>> ImportJsonAsync(ImportSenderSchemesCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "import-sender-schemes",
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Result<int>.Success(_composer.ImportSchemes(command.Json)));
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

    private static SenderSchemeDto ToDto(SenderScheme scheme) =>
        new(scheme.Id, scheme.Name, scheme.Transport.ToString().ToLowerInvariant(), scheme.Host, scheme.Port, scheme.PayloadHex, scheme.RepeatCount, scheme.IntervalMs);
}
