[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace NetLens.FullChain.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Text;
using NetLens.Cli;
using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using Xunit;

/// <summary>临时工作区：每个用例独立目录与 SQLite 库，释放时尽力清理。</summary>
internal sealed class TempWorkspace : IDisposable
{
    public TempWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "netlens-fullchain", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string DbPath => Path.Combine(Root, "netlens.db");

    public string FilePath(string name) => Path.Combine(Root, name);

    public string WriteFile(string name, byte[] bytes)
    {
        var path = FilePath(name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string WriteText(string name, string text)
    {
        var path = FilePath(name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时目录清理失败不影响测试结论（Windows 下 SQLite WAL 文件偶发延迟释放）。
        }
    }
}

/// <summary>CLI 调用结果。</summary>
internal sealed record CliResult(int Exit, string Out, string Err)
{
    public string Combined => Out + Err;
}

/// <summary>经真实 CLI 组合根驱动全链路（独立 SQLite 库 + 可注入离线网卡提供者）。</summary>
internal sealed class CliSession : IDisposable
{
    private readonly TempWorkspace _workspace;

    public CliSession(TempWorkspace? workspace = null)
    {
        _workspace = workspace ?? new TempWorkspace();
        OwnsWorkspace = workspace is null;
    }

    public bool OwnsWorkspace { get; }

    public TempWorkspace Workspace => _workspace;

    public string DbPath => _workspace.DbPath;

    public string Root => _workspace.Root;

    public Task<CliResult> RunAsync(params string[] args) => RunOnAsync(_workspace.DbPath, args);

    public static async Task<CliResult> RunOnAsync(string dbPath, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var allArgs = new List<string>(args) { "--db", dbPath, "--lang", "en" };
        var exit = await CliRunner.RunAsync(
            [.. allArgs],
            output,
            error,
            applyEncoding: null,
            autoEncoding: null,
            buildGraph: path => CliComposition.Build(path ?? dbPath, new OfflineInterfaceProvider()),
            environmentLanguage: "en",
            ct: TestContext.Current.CancellationToken).ConfigureAwait(true);
        return new CliResult(exit, output.ToString(), error.ToString());
    }

    public void Dispose()
    {
        if (OwnsWorkspace)
        {
            _workspace.Dispose();
        }
    }
}

/// <summary>离线网卡提供者：全链路用例不触碰 Npcap。</summary>
internal sealed class OfflineInterfaceProvider : INetworkInterfaceProvider
{
    public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => [];

    public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [];

    public string? DetectPrimaryInterface() => null;

    public bool IsAvailable(out string? reason)
    {
        reason = "离线测试环境未启用 Npcap。";
        return false;
    }
}

/// <summary>构造全链路测试用抓包文件与边界报文（无外部二进制依赖）。</summary>
internal static class FullChainData
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    public static string HttpRequestText(string host = "example.com", string path = "/index.html") =>
        $"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: netlens-fullchain\r\n\r\n";

    public static string HttpResponseText(string body = "hello fullchain", string contentType = "text/plain") =>
        $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    public static byte[] HttpRequestFrame(ushort srcPort = 12345, string path = "/index.html") =>
        TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], srcPort, 80, 1000, 0, 0x18, Encoding.ASCII.GetBytes(HttpRequestText(path: path)));

    public static byte[] HttpResponseFrame(ushort srcPort = 12345, string body = "hello fullchain") =>
        TcpFrame([10, 0, 0, 2], [10, 0, 0, 1], 80, srcPort, 5000, 1000 + (uint)Encoding.ASCII.GetByteCount(HttpRequestText()), 0x18, Encoding.ASCII.GetBytes(HttpResponseText(body)));

    public static byte[] DnsQueryFrame(ushort txid = 0x1234) =>
        Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [8, 8, 8, 8], Udp(53000, 53, DnsPayload(txid))));

    public static byte[] BuildChainPcap()
    {
        var request = HttpRequestFrame();
        var response = HttpResponseFrame();
        var dns = DnsQueryFrame();
        return BuildPcap(
        [
            (Start, request),
            (Start.AddMilliseconds(18), response),
            (Start.AddMilliseconds(40), dns),
        ]);
    }

    /// <summary>构造混合报文 pcap：每 3 帧一组（HTTP 请求 / 响应 / DNS），用于吞吐与并发导入。</summary>
    public static byte[] BuildMixedPcap(int packetCount)
    {
        var frames = new List<(DateTimeOffset Timestamp, byte[] Frame)>(packetCount);
        for (var i = 0; i < packetCount; i++)
        {
            var index = i / 3;
            var port = (ushort)(20000 + index % 4000);
            var frame = (i % 3) switch
            {
                0 => HttpRequestFrame(port, $"/item/{index}"),
                1 => HttpResponseFrame(port, $"response-{index}"),
                _ => DnsQueryFrame((ushort)(i / 3 % 60000)),
            };
            frames.Add((Start.AddMilliseconds(i * 2), frame));
        }

        return BuildPcap(frames);
    }

    public static byte[] BuildPcap(IReadOnlyList<(DateTimeOffset Timestamp, byte[] Frame)> packets)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(0xA1B2C3D4u);
        writer.Write((ushort)2);
        writer.Write((ushort)4);
        writer.Write(0);
        writer.Write(0);
        writer.Write(262144);
        writer.Write(1);
        foreach (var (timestamp, frame) in packets)
        {
            writer.Write((uint)timestamp.ToUnixTimeSeconds());
            writer.Write((uint)(timestamp.ToUnixTimeMilliseconds() % 1000 * 1000));
            writer.Write((uint)frame.Length);
            writer.Write((uint)frame.Length);
            writer.Write(frame);
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static byte[] EmptyPcap() => BuildPcap([]);

    public static byte[] TruncatedGlobalHeader() => BuildPcap([(Start, HttpRequestFrame())])[..10];

    public static byte[] TruncatedPacketData()
    {
        var full = BuildPcap([(Start, HttpRequestFrame())]);
        return full[..(full.Length - 20)];
    }

    public static byte[] BadMagic() => Encoding.ASCII.GetBytes("THIS-IS-NOT-A-CAPTURE-FILE-0123456789");

    public static byte[] EdgeFramePcap()
    {
        var frames = new List<(DateTimeOffset Timestamp, byte[] Frame)>
        {
            (Start, []),
            (Start.AddMilliseconds(1), [0x02, 0, 0, 0, 0, 2, 0x02, 0, 0, 0, 0, 1, 0x08, 0x00]),
            (Start.AddMilliseconds(2), Ethernet(0x0800, [0x45, 0x00, 0x00, 0x60, 0x00, 0x00, 0x00, 0x00, 0x40, 0x06, 0x00, 0x00, 10, 0, 0, 1, 10, 0, 0, 2])),
            (Start.AddMilliseconds(3), Ethernet(0x0800, Ipv4(6, [10, 0, 0, 1], [10, 0, 0, 2], BadDataOffsetTcp()))),
            (Start.AddMilliseconds(4), Ethernet(0x0800, Ipv4(17, [10, 0, 0, 1], [10, 0, 0, 2], Udp(40000, 40001, new byte[60000])))),
            (Start.AddMilliseconds(5), Ethernet(0x88B5, Encoding.ASCII.GetBytes("unknown-ethertype-payload"))),
            (Start.AddMilliseconds(6), TcpFrame([10, 0, 0, 1], [10, 0, 0, 2], 44321, 443, 1000, 0, 0x18, [0x16, 0x03, 0x03, 0x00, 0x02, 0x00, 0x2F])),
        };
        return BuildPcap(frames);
    }

    public static byte[] TcpFrame(
        byte[] srcIp,
        byte[] dstIp,
        ushort srcPort,
        ushort dstPort,
        uint sequence,
        uint acknowledgment,
        byte flags,
        byte[] payload) =>
        Ethernet(0x0800, Ipv4(6, srcIp, dstIp, Tcp(srcPort, dstPort, sequence, acknowledgment, flags, payload)));

    public static byte[] UdpFrame(byte[] srcIp, byte[] dstIp, ushort srcPort, ushort dstPort, byte[] payload) =>
        Ethernet(0x0800, Ipv4(17, srcIp, dstIp, Udp(srcPort, dstPort, payload)));

    public static byte[] HttpGetFrame() => HttpRequestFrame();

    private static byte[] BadDataOffsetTcp()
    {
        var segment = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(segment, 12345);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), 80);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(4), 1000);
        segment[12] = 0x00;
        segment[13] = 0x18;
        return segment;
    }

    private static byte[] Ethernet(ushort etherType, byte[] payload)
    {
        var frame = new byte[14 + payload.Length];
        byte[] dst = [0x02, 0x00, 0x00, 0x00, 0x00, 0x02];
        byte[] src = [0x02, 0x00, 0x00, 0x00, 0x00, 0x01];
        dst.CopyTo(frame, 0);
        src.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), etherType);
        payload.CopyTo(frame, 14);
        return frame;
    }

    private static byte[] Ipv4(byte protocol, byte[] src, byte[] dst, byte[] payload)
    {
        var packet = new byte[20 + payload.Length];
        packet[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 0x1234);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), 0x4000);
        packet[8] = 64;
        packet[9] = protocol;
        src.CopyTo(packet, 12);
        dst.CopyTo(packet, 16);
        payload.CopyTo(packet, 20);
        return packet;
    }

    private static byte[] Tcp(ushort srcPort, ushort dstPort, uint sequence, uint acknowledgment, byte flags, byte[] payload)
    {
        var segment = new byte[20 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(4), sequence);
        BinaryPrimitives.WriteUInt32BigEndian(segment.AsSpan(8), acknowledgment);
        segment[12] = 0x50;
        segment[13] = flags;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(14), 65535);
        payload.CopyTo(segment, 20);
        return segment;
    }

    private static byte[] Udp(ushort srcPort, ushort dstPort, byte[] payload)
    {
        var datagram = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(datagram, srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2), dstPort);
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(4), (ushort)datagram.Length);
        payload.CopyTo(datagram, 8);
        return datagram;
    }

    private static byte[] DnsPayload(ushort txid)
    {
        var dns = new byte[12 + 13 + 4];
        BinaryPrimitives.WriteUInt16BigEndian(dns, txid);
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(2), 0x0100);
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(4), 1);
        var offset = 12;
        dns[offset++] = 7;
        Encoding.ASCII.GetBytes("example").CopyTo(dns, offset);
        offset += 7;
        dns[offset++] = 3;
        Encoding.ASCII.GetBytes("com").CopyTo(dns, offset);
        offset += 3;
        dns[offset++] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(offset), 1);
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(offset + 2), 1);
        return dns;
    }
}
