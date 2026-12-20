namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Classification;
using NetLens.Services.Query;

/// <summary>用例：获取单包详情（协议树 + 专家信息 + 分类/着色）。</summary>
public sealed class GetPacketDetailUseCase
{
    private readonly PacketInspectionService _inspection;
    private readonly UseCaseRunner _runner;
    private readonly ClassificationService? _classification;

    /// <summary>构造包详情用例；注入 <see cref="ClassificationService"/> 时附加分类与着色。</summary>
    public GetPacketDetailUseCase(PacketInspectionService inspection, UseCaseRunner runner, ClassificationService? classification = null)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(runner);
        _inspection = inspection;
        _runner = runner;
        _classification = classification;
    }

    /// <summary>执行查询；包不存在返回 NotFound。</summary>
    public Task<Result<PacketDetailDto>> ExecuteAsync(long packetId, CancellationToken ct) =>
        _runner.RunAsync(
            "get-packet-detail",
            async token =>
            {
                if (packetId <= 0)
                {
                    return Result<PacketDetailDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
                }

                var inspection = await _inspection.InspectAsync(packetId, token).ConfigureAwait(false);
                if (inspection is null)
                {
                    return Result<PacketDetailDto>.Failure(new ErrorInfo(ErrorKind.NotFound, "app.packet.not_found", $"包不存在：{packetId}。"));
                }

                var detail = DtoMapper.ToDetail(inspection.Record, inspection.Dissection);
                if (_classification is not null)
                {
                    detail = await AttachClassificationAsync(detail, inspection, token).ConfigureAwait(false);
                }

                return Result<PacketDetailDto>.Success(detail);
            },
            ct);

    private async Task<PacketDetailDto> AttachClassificationAsync(PacketDetailDto detail, PacketInspection inspection, CancellationToken ct)
    {
        var classified = await _classification!.ClassifyAsync(inspection.Record, inspection.Dissection, ct).ConfigureAwait(false);
        var experts = classified.Experts.Count == 0
            ? detail.Experts
            : (IReadOnlyList<ExpertDto>)[.. detail.Experts, .. classified.Experts.Select(DtoMapper.ToDto)];
        return detail with
        {
            Classification = DtoMapper.ToDto(classified),
            Experts = experts,
        };
    }
}
