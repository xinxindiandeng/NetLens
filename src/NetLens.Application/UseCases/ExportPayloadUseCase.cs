namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Exporting;

/// <summary>
/// 用例：导出单包传输层载荷或流单方向重组载荷（Hex / Base64 / Raw / Text）。
/// 只编排 <see cref="PayloadExportService"/> 与 DTO 映射，不重复校验与写盘逻辑。
/// </summary>
public sealed class ExportPayloadUseCase
{
    private readonly PayloadExportService _payload;
    private readonly UseCaseRunner _runner;

    /// <summary>构造载荷导出用例。</summary>
    /// <param name="payload">载荷导出服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ExportPayloadUseCase(PayloadExportService payload, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(runner);
        _payload = payload;
        _runner = runner;
    }

    /// <summary>导出单包传输层载荷；参数非法/来源不可用/空载荷返回结构化失败（不抛可预期异常）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="format">载荷导出格式。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PayloadExportDto>> ExecutePacketAsync(long packetId, PayloadExportFormat format, string outputPath, CancellationToken ct) =>
        _runner.RunAsync(
            "export-packet-payload",
            async token =>
            {
                var result = await _payload.ExportPacketAsync(packetId, format, outputPath, token).ConfigureAwait(false);
                return result.IsSuccess
                    ? Result<PayloadExportDto>.Success(ToDto(result.Value!))
                    : Result<PayloadExportDto>.Failure(result.Error!);
            },
            ct);

    /// <summary>导出流单方向重组载荷；流不存在/方向无载荷/参数非法返回结构化失败（不抛可预期异常）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="flowId">流 ID。</param>
    /// <param name="direction">方向。</param>
    /// <param name="maxBytes">最多保留的载荷字节数。</param>
    /// <param name="format">载荷导出格式。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PayloadExportDto>> ExecuteFlowAsync(
        long sessionId,
        long flowId,
        FlowDirection direction,
        int maxBytes,
        PayloadExportFormat format,
        string outputPath,
        CancellationToken ct) =>
        _runner.RunAsync(
            "export-flow-payload",
            async token =>
            {
                var result = await _payload.ExportFlowAsync(sessionId, flowId, direction, maxBytes, format, outputPath, token).ConfigureAwait(false);
                return result.IsSuccess
                    ? Result<PayloadExportDto>.Success(ToDto(result.Value!))
                    : Result<PayloadExportDto>.Failure(result.Error!);
            },
            ct);

    private static PayloadExportDto ToDto(PayloadExportOutcome outcome) => new(
        outcome.Target == PayloadExportTarget.Packet ? "packet" : "flow",
        outcome.TargetId,
        outcome.Direction switch
        {
            FlowDirection.Forward => "forward",
            FlowDirection.Reverse => "reverse",
            _ => null,
        },
        FormatName(outcome.Format),
        outcome.OutputPath,
        outcome.PayloadBytes,
        outcome.FileBytes);

    private static string FormatName(PayloadExportFormat format) => format switch
    {
        PayloadExportFormat.Hex => "hex",
        PayloadExportFormat.Base64 => "base64",
        PayloadExportFormat.Raw => "raw",
        PayloadExportFormat.Text => "text",
        _ => format.ToString().ToLowerInvariant(),
    };
}
