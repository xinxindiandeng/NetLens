namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Query;
using NetLens.Services.Toolbox;

/// <summary>用例：取单包原始字节的 Hex（工具箱「带入当前包」用），超长按 <c>maxBytes</c> 截断。</summary>
public sealed class GetPacketHexUseCase
{
    /// <summary>默认最多返回的字节数，避免大包把界面输入框塞爆。</summary>
    public const int DefaultMaxBytes = 2048;

    private readonly PacketInspectionService _inspection;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public GetPacketHexUseCase(PacketInspectionService inspection, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(runner);
        _inspection = inspection;
        _runner = runner;
    }

    /// <summary>执行查询；包不存在返回 NotFound。</summary>
    public Task<Result<PacketHexDto>> ExecuteAsync(long packetId, int maxBytes, CancellationToken ct) =>
        _runner.RunAsync(
            "get-packet-hex",
            async token =>
            {
                if (packetId <= 0)
                {
                    return Result<PacketHexDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
                }

                var inspection = await _inspection.InspectAsync(packetId, token).ConfigureAwait(false);
                if (inspection is null)
                {
                    return Result<PacketHexDto>.Failure(new ErrorInfo(ErrorKind.NotFound, "app.packet.not_found", $"包不存在：{packetId}。"));
                }

                if (inspection.Record.Buffer is not { } buffer)
                {
                    return Result<PacketHexDto>.Failure(new ErrorInfo(ErrorKind.NotFound, "app.packet.no_bytes", $"包 {packetId} 没有可用字节（可能已被释放）。"));
                }

                var limit = maxBytes <= 0 ? DefaultMaxBytes : Math.Min(maxBytes, buffer.CapturedLength);
                var hex = ProtocolToolbox.ToHex(buffer.Memory.Span[..limit]);
                return Result<PacketHexDto>.Success(new PacketHexDto(
                    inspection.Record.Id,
                    inspection.Record.Sequence,
                    buffer.CapturedLength,
                    hex,
                    Truncated: limit < buffer.CapturedLength));
            },
            ct);
}
