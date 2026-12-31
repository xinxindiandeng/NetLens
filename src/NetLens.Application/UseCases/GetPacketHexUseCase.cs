namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Binary;
using NetLens.Services.Query;
using NetLens.Services.Toolbox;

/// <summary>用例：取单包字节的 Hex（工具箱「带入当前包」与详情坞字节查看器），超长按 <c>maxBytes</c> 截断。</summary>
public sealed class GetPacketHexUseCase
{
    /// <summary>默认最多返回的字节数，避免大包把界面输入框塞爆。</summary>
    public const int DefaultMaxBytes = 2048;

    private readonly PacketBinaryViewService _binary;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例；未提供 <paramref name="binary"/> 时按检视服务新建字节视图服务。</summary>
    /// <param name="inspection">单包检视服务。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="binary">包字节视图服务（可选）。</param>
    public GetPacketHexUseCase(PacketInspectionService inspection, UseCaseRunner runner, PacketBinaryViewService? binary = null)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(runner);
        _binary = binary ?? new PacketBinaryViewService(inspection);
        _runner = runner;
    }

    /// <summary>执行查询；包不存在返回 NotFound，来源不可用返回 <see cref="PacketHexDto.Unavailable"/> + 原因（§24.2 B4）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="maxBytes">最多返回的字节数。</param>
    /// <param name="ct">取消令牌。</param>
    /// <param name="source">字节来源（缺省原始帧）。</param>
    /// <param name="offset">窗口起点（字节，相对来源起点）；按窗口分页时由界面递增。</param>
    public Task<Result<PacketHexDto>> ExecuteAsync(long packetId, int maxBytes, CancellationToken ct, ByteViewSource source = ByteViewSource.RawFrame, int offset = 0) =>
        _runner.RunAsync(
            "get-packet-hex",
            async token =>
            {
                var window = await _binary.GetWindowAsync(packetId, source, offset, maxBytes <= 0 ? DefaultMaxBytes : maxBytes, token).ConfigureAwait(false);
                if (!window.IsSuccess)
                {
                    return Result<PacketHexDto>.Failure(window.Error!);
                }

                var value = window.Value!;
                return Result<PacketHexDto>.Success(new PacketHexDto(
                    value.PacketId,
                    value.Sequence,
                    value.TotalBytes,
                    value.Unavailable ? string.Empty : ToolboxFacade.ToHex(value.Bytes),
                    value.Truncated,
                    value.Source,
                    Unavailable: value.Unavailable,
                    SourceNote: value.SourceNote,
                    Regions: value.Regions,
                    Offset: value.Offset,
                    FocusOffset: value.FocusOffset));
            },
            ct);
}
