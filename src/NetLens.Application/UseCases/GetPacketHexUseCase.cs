namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Query;
using NetLens.Services.Toolbox;

/// <summary>用例：取单包字节的 Hex（工具箱「带入当前包」与详情坞字节查看器），超长按 <c>maxBytes</c> 截断。</summary>
public sealed class GetPacketHexUseCase
{
    /// <summary>默认最多返回的字节数，避免大包把界面输入框塞爆。</summary>
    public const int DefaultMaxBytes = 2048;

    private const int UdpHeaderLength = 8;

    private const int Ipv6HeaderLength = 40;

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

                ReadOnlyMemory<byte> bytes;
                string? note;
                var baseOffset = 0;
                switch (source)
                {
                    case ByteViewSource.RawFrame:
                        bytes = buffer.Memory;
                        note = null;
                        break;
                    case ByteViewSource.TransportPayload:
                        if (!TryTransportPayload(inspection, buffer, out bytes, out baseOffset, out var reason))
                        {
                            return Unavailable(inspection, source, reason);
                        }

                        note = $"载荷起点 = 帧内偏移 0x{baseOffset:X4}（链路/IP/传输头之后）";
                        break;
                    case ByteViewSource.ReassembledStream:
                        return Unavailable(inspection, source, "TCP 重组流尚未接入（需 Kernel IPacketByteSource 提供流内偏移）。");
                    case ByteViewSource.DecryptedAppLayer:
                        return Unavailable(inspection, source, "该包没有可用明文（需会话密钥解锁，且用户显式开启明文显示）。");
                    default:
                        return Unavailable(inspection, source, "改包预览仅在改包工作台由 ModificationService.Preview 提供。");
                }

                // §24.2（10）按窗口分页：窗口起点夹到字节总长内，窗口长度再按 maxBytes 截断
                var windowStart = Math.Clamp(offset, 0, bytes.Length);
                var limit = maxBytes <= 0 ? DefaultMaxBytes : maxBytes;
                var take = Math.Min(limit, bytes.Length - windowStart);
                var hex = ProtocolToolbox.ToHex(bytes.Span.Slice(windowStart, take));
                return Result<PacketHexDto>.Success(new PacketHexDto(
                    inspection.Record.Id,
                    inspection.Record.Sequence,
                    bytes.Length,
                    hex,
                    Truncated: windowStart + take < bytes.Length,
                    source,
                    SourceNote: note,
                    Regions: BuildRegions(inspection, baseOffset + windowStart, take),
                    Offset: windowStart));
            },
            ct);

    private static Result<PacketHexDto> Unavailable(PacketInspection inspection, ByteViewSource source, string reason) =>
        Result<PacketHexDto>.Success(new PacketHexDto(
            inspection.Record.Id,
            inspection.Record.Sequence,
            0,
            string.Empty,
            Truncated: false,
            source,
            Unavailable: true,
            SourceNote: reason));

    /// <summary>
    /// 取 TCP/UDP 载荷区间：起点 = 传输层头之后，长度按 TCP 的 <c>tcp.len</c> / UDP 的 <c>udp.length</c> 字段夹到捕获长度内。
    /// IP 分片、非 TCP/UDP、空载荷都视为不可用（§24.2（2））。
    /// </summary>
    private static bool TryTransportPayload(PacketInspection inspection, PacketBuffer buffer, out ReadOnlyMemory<byte> bytes, out int start, out string reason)
    {
        bytes = ReadOnlyMemory<byte>.Empty;
        start = 0;
        var dissection = inspection.Dissection;
        var transport = dissection?.Layer("tcp") ?? dissection?.Layer("udp");
        if (transport is null)
        {
            reason = "无传输层载荷（非 TCP/UDP、IP 分片或解析未到达传输层）。";
            return false;
        }

        start = transport.Offset + transport.Length;
        var declared = transport.Id == ProtocolId.Tcp
            ? FieldValue(transport, "tcp.len")
            : FieldValue(transport, "udp.length") - UdpHeaderLength;
        var length = declared > 0 ? declared : buffer.CapturedLength - start;
        var take = Math.Min(length, buffer.CapturedLength - start);
        if (start < 0 || take <= 0)
        {
            reason = "该包没有传输层载荷（空载荷）。";
            return false;
        }

        bytes = buffer.Memory.Slice(start, take);
        reason = string.Empty;
        return true;
    }

    private static int FieldValue(ProtocolNode node, string filterName) =>
        node.Field(filterName)?.Value is { } value ? Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    /// <summary>
    /// 网络层声明的报文结束位置（帧内偏移）：IPv4 取 <c>ip.len</c>、IPv6 取 40 + <c>ipv6.plen</c>；
    /// 返回 0 表示字段缺失，此时不产出填充区（宁可少一段色带，也不臆造）。
    /// </summary>
    private static int DeclaredFrameEnd(ProtocolNode? network)
    {
        if (network is null)
        {
            return 0;
        }

        var declared = network.FilterName switch
        {
            "ip" => FieldValue(network, "ip.len"),
            "ipv6" => Ipv6HeaderLength + FieldValue(network, "ipv6.plen"),
            _ => 0,
        };
        return declared > 0 ? network.Offset + declared : 0;
    }

    /// <summary>
    /// 按已解析层的起始偏移切协议分区（§24.2（4））：链路 / 网络 / 传输头各自到下一层开头为止，传输头之后到帧尾为应用层。
    /// 不用层节点的 <c>Length</c>——链路与 IP 节点记的是「剩余长度」而非头长；区间换算到当前来源窗口并裁剪，完全在窗口外的丢弃。
    /// </summary>
    private static List<ByteRegion> BuildRegions(PacketInspection inspection, int baseOffset, int byteCount)
    {
        var regions = new List<ByteRegion>(4);
        if (inspection.Dissection is not { } dissection || byteCount <= 0)
        {
            return regions;
        }

        var frameEnd = Math.Min(inspection.Record.Buffer?.CapturedLength ?? baseOffset + byteCount, baseOffset + byteCount);
        var eth = dissection.Layer("eth");
        var net = dissection.Layer("ip") ?? dissection.Layer("ipv6");
        var trans = dissection.Layer("tcp") ?? dissection.Layer("udp");

        var netStart = net?.Offset ?? trans?.Offset ?? frameEnd;
        var transStart = trans?.Offset ?? frameEnd;
        var transEnd = trans is null ? transStart : transStart + trans.Length;
        var appStart = trans is null ? netStart : transEnd;
        // 网络层声明的报文长度小于捕获长度时，尾部多出来的字节是以太网补齐 / 不解析尾部
        var declaredEnd = DeclaredFrameEnd(net);
        var contentEnd = declaredEnd > 0 ? Math.Min(declaredEnd, frameEnd) : frameEnd;

        Add(ByteRegionKind.Link, eth?.Offset ?? int.MinValue, netStart);
        Add(ByteRegionKind.Network, net?.Offset ?? int.MinValue, trans is null ? frameEnd : transStart);
        Add(ByteRegionKind.Transport, transStart, transEnd);
        Add(ByteRegionKind.App, appStart, contentEnd);
        Add(ByteRegionKind.Padding, Math.Max(contentEnd, appStart), frameEnd);
        return regions;

        void Add(ByteRegionKind kind, int frameStart, int frameStop)
        {
            if (frameStart == int.MinValue || frameStop <= frameStart)
            {
                return;
            }

            var start = frameStart - baseOffset;
            var stop = frameStop - baseOffset;
            start = Math.Max(start, 0);
            stop = Math.Min(stop, byteCount);
            if (stop <= start)
            {
                return;
            }

            regions.Add(new ByteRegion(kind, start, stop - start));
        }
    }
}
