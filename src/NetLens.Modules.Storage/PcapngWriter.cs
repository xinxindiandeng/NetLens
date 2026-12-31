namespace NetLens.Modules.Storage;

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>pcapng 导出器：Section Header + Interface Description + Enhanced Packet（小端、微秒分辨率）。</summary>
public sealed class PcapngWriter : IExporter
{
    private const uint SectionHeaderType = 0x0A0D0D0A;
    private const uint InterfaceDescriptionType = 1;
    private const uint EnhancedPacketType = 6;
    private const int SnapLength = 262144;

    private readonly ISessionStore _store;

    /// <summary>构造 pcapng 导出器。</summary>
    public PcapngWriter(ISessionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <inheritdoc />
    public string Id => "pcapng";

    /// <inheritdoc />
    public string DisplayName => "PCAP Next Generation";

    /// <inheritdoc />
    public string FileExtension => ".pcapng";

    /// <inheritdoc />
    public async ValueTask ExportAsync(ExportRequest request, Stream output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        await WriteSectionHeaderAsync(output, ct).ConfigureAwait(false);
        var interfaces = new Dictionary<int, ushort>();

        if (request.PacketIds is { Count: > 0 } ids)
        {
            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                var packet = await _store.GetPacketAsync(id, ct).ConfigureAwait(false);
                if (packet is not null)
                {
                    var interfaceId = await EnsureInterfaceAsync(output, interfaces, packet.LinkType, ct).ConfigureAwait(false);
                    await WriteEnhancedPacketAsync(output, packet, interfaceId, ct).ConfigureAwait(false);
                }
            }

            return;
        }

        await foreach (var packet in EnumerateSessionAsync(request.SessionId, ct).ConfigureAwait(false))
        {
            var interfaceId = await EnsureInterfaceAsync(output, interfaces, packet.LinkType, ct).ConfigureAwait(false);
            await WriteEnhancedPacketAsync(output, packet, interfaceId, ct).ConfigureAwait(false);
        }
    }

    private async IAsyncEnumerable<PacketRecord> EnumerateSessionAsync(long sessionId, [EnumeratorCancellation] CancellationToken ct)
    {
        long? after = null;
        while (true)
        {
            var count = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                count++;
                after = packet.Sequence;
                yield return packet;
            }

            if (count < PacketQuery.MaxLimit)
            {
                yield break;
            }
        }
    }

    private static async ValueTask WriteSectionHeaderAsync(Stream output, CancellationToken ct)
    {
        var buffer = new byte[28];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], SectionHeaderType);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], 28);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..12], 0x1A2B3C4D);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..14], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..16], 0);
        BinaryPrimitives.WriteInt64LittleEndian(span[16..24], -1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..28], 28);
        await output.WriteAsync(buffer, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 按链路类型分配接口 ID：同一链路类型共用一个 IDB，新链路类型（多网卡混合会话、回环 + 以太网）
    /// 首次出现时就地补写一个 IDB。pcapng 允许 IDB 出现在区块流任意位置，只要被引用前已定义。
    /// </summary>
    private static async ValueTask<ushort> EnsureInterfaceAsync(
        Stream output,
        Dictionary<int, ushort> interfaces,
        int linkType,
        CancellationToken ct)
    {
        if (interfaces.TryGetValue(linkType, out var existing))
        {
            return existing;
        }

        var id = (ushort)interfaces.Count;
        interfaces[linkType] = id;
        await WriteInterfaceDescriptionAsync(output, linkType, ct).ConfigureAwait(false);
        return id;
    }

    private static async ValueTask WriteInterfaceDescriptionAsync(Stream output, int linkType, CancellationToken ct)
    {
        var buffer = new byte[20];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], InterfaceDescriptionType);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], 20);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..10], (ushort)linkType);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..12], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..16], SnapLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], 20);
        await output.WriteAsync(buffer, ct).ConfigureAwait(false);
    }

    private static async ValueTask WriteEnhancedPacketAsync(Stream output, PacketRecord packet, ushort interfaceId, CancellationToken ct)
    {
        var data = packet.Buffer?.Memory ?? ReadOnlyMemory<byte>.Empty;
        var capturedLength = data.Length;
        var originalLength = Math.Max(packet.OriginalLength, capturedLength);
        var paddedLength = (capturedLength + 3) & ~3;
        var totalLength = 32 + paddedLength;
        var buffer = new byte[totalLength];
        var span = buffer.AsSpan();

        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], EnhancedPacketType);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..8], (uint)totalLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..12], interfaceId);
        var timestampMicros = Math.Max(0L, (packet.Timestamp.ToUniversalTime() - DateTimeOffset.UnixEpoch).TotalMicroseconds is var value && value > 0 ? (long)value : 0L);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..16], (uint)(timestampMicros >> 32));
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..20], (uint)(timestampMicros & 0xFFFFFFFF));
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..24], (uint)capturedLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..28], (uint)originalLength);
        data.Span.CopyTo(span[28..(28 + capturedLength)]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(totalLength - 4)..], (uint)totalLength);
        await output.WriteAsync(buffer, ct).ConfigureAwait(false);
    }
}
