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
    private const int LinkTypeEthernet = 1;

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
        await WriteInterfaceDescriptionAsync(output, await ResolveLinkTypeAsync(request, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

        if (request.PacketIds is { Count: > 0 } ids)
        {
            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                var packet = await _store.GetPacketAsync(id, ct).ConfigureAwait(false);
                if (packet is not null)
                {
                    await WriteEnhancedPacketAsync(output, packet, ct).ConfigureAwait(false);
                }
            }

            return;
        }

        await foreach (var packet in EnumerateSessionAsync(request.SessionId, ct).ConfigureAwait(false))
        {
            await WriteEnhancedPacketAsync(output, packet, ct).ConfigureAwait(false);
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
    /// 用首包推断接口链路类型：回环接口的帧带 4 字节 AF 头（DLT_NULL），若 IDB 一律写 Ethernet，
    /// 导出的 pcapng 在 Wireshark/tshark 里会被解析成 data 而不是 IP。
    /// </summary>
    /// <remarks>ponytail: 只取首包推断——单接口抓包下链路类型恒定；多接口混合导出需要每接口一个 IDB，等真有需要再扩展。</remarks>
    private async ValueTask<int> ResolveLinkTypeAsync(ExportRequest request, CancellationToken ct)
    {
        if (request.PacketIds is { Count: > 0 } ids)
        {
            var single = await _store.GetPacketAsync(ids[0], ct).ConfigureAwait(false);
            return single?.LinkType ?? LinkTypeEthernet;
        }

        await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(request.SessionId, null, 1), ct).ConfigureAwait(false))
        {
            return packet.LinkType;
        }

        return LinkTypeEthernet;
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

    private static async ValueTask WriteEnhancedPacketAsync(Stream output, PacketRecord packet, CancellationToken ct)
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
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..12], 0);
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
