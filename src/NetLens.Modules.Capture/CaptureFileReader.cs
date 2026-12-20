namespace NetLens.Modules.Capture;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>离线抓包文件识别与读取（pcap / pcapng 自动识别）。</summary>
public static class CaptureFileReader
{
    private const uint PcapMagicMicro = 0xA1B2C3D4;
    private const uint PcapMagicNano = 0xA1B23C4D;
    private const uint PcapNgSectionHeader = 0x0A0D0D0A;

    /// <summary>探测文件格式。</summary>
    public static ImportFormat Detect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var position = stream.CanSeek ? stream.Position : 0;
        Span<byte> magic = stackalloc byte[4];
        var read = stream.Read(magic);
        if (stream.CanSeek)
        {
            stream.Position = position;
        }

        if (read < 4)
        {
            return ImportFormat.Auto;
        }

        var little = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(magic);
        var big = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(magic);
        if (little == PcapNgSectionHeader || big == PcapNgSectionHeader)
        {
            return ImportFormat.PcapNg;
        }

        return little is PcapMagicMicro or PcapMagicNano || big is PcapMagicMicro or PcapMagicNano
            ? ImportFormat.Pcap
            : ImportFormat.Auto;
    }

    /// <summary>按文件头自动识别并读取全部原始包。</summary>
    public static IEnumerable<RawPacket> Read(Stream stream, ImportFormat format = ImportFormat.Auto)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var detected = format == ImportFormat.Auto ? Detect(stream) : format;
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        return detected switch
        {
            ImportFormat.Pcap => PcapReader.Read(stream),
            ImportFormat.PcapNg => PcapngReader.Read(stream),
            _ => throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "capture.file.unsupported",
                "无法识别的抓包文件格式（仅支持 pcap / pcapng）。")),
        };
    }
}
