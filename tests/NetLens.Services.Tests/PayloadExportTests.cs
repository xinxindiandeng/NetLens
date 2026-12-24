namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using Xunit;

/// <summary>
/// 载荷文本导出（§4.8 <c>TextPayloadExporter</c> + <c>PayloadExportService</c>）：
/// 四种格式字节级布局、单包传输层载荷提取、流单方向重组载荷（TCP/UDP）、原子写与错误分支。
/// </summary>
public sealed class PayloadExportTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
    private const string RequestText = "GET /hello HTTP/1.1\r\nHost: example.com\r\n\r\n";
    private const string ResponseText = "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK";

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public PayloadExportTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败。
        }
    }

    [Fact]
    public async Task TextPayloadExporter_HexDump_HasOffsetHexAndAsciiColumns()
    {
        var payload = Encoding.ASCII.GetBytes("Hello, NetLens!\nok");
        var bytes = await CaptureAsync(stream => TextPayloadExporter.ExportAsync(payload, stream, PayloadExportFormat.Hex, CancellationToken.None));
        var text = Encoding.UTF8.GetString(bytes);

        var lines = text.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal(string.Empty, lines[2]);
        Assert.StartsWith("00000000  48 65 6c 6c 6f 2c 20 4e  65 74 4c 65 6e 73 21 0a  |Hello, NetLens!.|", text, StringComparison.Ordinal);
        Assert.Equal("00000010  6f 6b", lines[1][..15]);
        Assert.EndsWith("|ok|", lines[1], StringComparison.Ordinal);
        Assert.All(lines[..2], line => Assert.Equal(8 + 2 + 48 + 3 + (line.StartsWith("00000010", StringComparison.Ordinal) ? 2 : 16) + 1, line.Length));
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.NotEqual((byte)0xEF, bytes[0]);
    }

    [Fact]
    public async Task TextPayloadExporter_Base64WrapsAt76_RawAndTextFollowEncodingRules()
    {
        var payload = Enumerable.Repeat((byte)'A', 120).ToArray();
        var base64 = Encoding.ASCII.GetString(await CaptureAsync(stream => TextPayloadExporter.ExportAsync(payload, stream, PayloadExportFormat.Base64, CancellationToken.None)));
        var lines = base64.Split('\n');
        Assert.Equal(string.Empty, lines[^1]);
        Assert.Equal(3, lines.Length - 1);
        Assert.Equal(76, lines[0].Length);
        Assert.Equal(76, lines[1].Length);
        Assert.Equal(8, lines[2].Length);
        Assert.Equal(Convert.ToBase64String(payload), string.Concat(lines[..^1]));

        var shortBase64 = Encoding.ASCII.GetString(await CaptureAsync(stream => TextPayloadExporter.ExportAsync("hi"u8.ToArray(), stream, PayloadExportFormat.Base64, CancellationToken.None)));
        Assert.Equal("aGk=\n", shortBase64);

        var raw = await CaptureAsync(stream => TextPayloadExporter.ExportAsync(payload, stream, PayloadExportFormat.Raw, CancellationToken.None));
        Assert.Equal(payload, raw);

        var utf8 = Encoding.UTF8.GetBytes("你好，NetLens！\r\n");
        var asText = await CaptureAsync(stream => TextPayloadExporter.ExportAsync(utf8, stream, PayloadExportFormat.Text, CancellationToken.None));
        Assert.Equal(utf8, asText);

        // 非法 UTF-8（Latin-1 字节）回退 Latin-1 再按 UTF-8 写出：0xE9 → U+00E9（C3 A9）。
        var latin1 = await CaptureAsync(stream => TextPayloadExporter.ExportAsync(new byte[] { 0x48, 0xE9, 0x6C, 0x6C, 0x6F }, stream, PayloadExportFormat.Text, CancellationToken.None));
        Assert.Equal(new byte[] { 0x48, 0xC3, 0xA9, 0x6C, 0x6C, 0x6F }, latin1);
    }

    [Fact]
    public async Task TextPayloadExporter_EmptyPayloadWritesNothing_AndRejectsInvalidArguments()
    {
        foreach (var format in new[] { PayloadExportFormat.Hex, PayloadExportFormat.Base64, PayloadExportFormat.Raw, PayloadExportFormat.Text })
        {
            var bytes = await CaptureAsync(stream => TextPayloadExporter.ExportAsync(ReadOnlyMemory<byte>.Empty, stream, format, CancellationToken.None));
            Assert.Empty(bytes);
        }

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            CaptureAsync(stream => TextPayloadExporter.ExportAsync("a"u8.ToArray(), stream, (PayloadExportFormat)99, CancellationToken.None)));
        var readOnly = new MemoryStream("abc"u8.ToArray(), writable: false);
        await Assert.ThrowsAsync<ArgumentException>(() => TextPayloadExporter.ExportAsync("a"u8.ToArray(), readOnly, PayloadExportFormat.Hex, CancellationToken.None));
    }

    [Fact]
    public async Task PacketPayload_AllFormats_ExtractTransportPayloadAndReportOutcome()
    {
        var packet = PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, Encoding.ASCII.GetBytes(RequestText));
        using var host = await CreateHostAsync("packet.pcap", [(Start, packet)]);
        var useCase = host.ExportPayloadUseCase();
        var payload = Encoding.ASCII.GetBytes(RequestText);

        var hexPath = Path.Combine(_workspace, "nested", "p1.hex");
        var hex = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Hex, hexPath, CancellationToken.None);
        Assert.True(hex.IsSuccess);
        var hexDto = hex.Value!;
        Assert.Equal("packet", hexDto.Target);
        Assert.Equal(1, hexDto.TargetId);
        Assert.Null(hexDto.Direction);
        Assert.Equal("hex", hexDto.Format);
        Assert.Equal(Path.GetFullPath(hexPath), hexDto.OutputPath);
        Assert.Equal(payload.Length, hexDto.PayloadBytes);
        Assert.Equal(new FileInfo(hexPath).Length, hexDto.FileBytes);
        var hexText = await File.ReadAllTextAsync(hexPath, TestContext.Current.CancellationToken);
        Assert.StartsWith("00000000  47 45 54 20 2f 68 65 6c  6c 6f 20 48 54 54 50 2f  |GET /hello HTTP/|", hexText, StringComparison.Ordinal);
        Assert.DoesNotContain("02 00 00 00 00 02", hexText, StringComparison.Ordinal);
        Assert.DoesNotContain("45 00", hexText, StringComparison.Ordinal);

        var rawPath = Path.Combine(_workspace, "p1.bin");
        var raw = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Raw, rawPath, CancellationToken.None);
        Assert.True(raw.IsSuccess);
        Assert.Equal(payload, await File.ReadAllBytesAsync(rawPath, TestContext.Current.CancellationToken));

        var base64Path = Path.Combine(_workspace, "p1.b64");
        var base64 = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Base64, base64Path, CancellationToken.None);
        Assert.True(base64.IsSuccess);
        Assert.Equal(Convert.ToBase64String(payload) + "\n", await File.ReadAllTextAsync(base64Path, TestContext.Current.CancellationToken));

        var textPath = Path.Combine(_workspace, "p1.txt");
        var text = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Text, textPath, CancellationToken.None);
        Assert.True(text.IsSuccess);
        Assert.Equal(RequestText, await File.ReadAllTextAsync(textPath, TestContext.Current.CancellationToken));
        Assert.Equal("text", text.Value!.Format);
    }

    [Fact]
    public async Task PacketPayload_Errors_InvalidIdEmptyPayloadEmptyPathAndAtomicFailure()
    {
        var ack = PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x10, []);
        using var host = await CreateHostAsync("ack.pcap", [(Start, ack)]);
        var useCase = host.ExportPayloadUseCase();
        var outputPath = Path.Combine(_workspace, "out.hex");

        var invalid = await useCase.ExecutePacketAsync(0, PayloadExportFormat.Hex, outputPath, CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("app.payload.invalid_packet", invalid.Error.Code);

        var emptyPath = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Hex, " ", CancellationToken.None);
        Assert.False(emptyPath.IsSuccess);
        Assert.Equal("app.payload.empty_path", emptyPath.Error!.Code);

        var empty = await useCase.ExecutePacketAsync(1, PayloadExportFormat.Hex, outputPath, CancellationToken.None);
        Assert.False(empty.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, empty.Error!.Kind);
        Assert.Equal("app.payload.unavailable", empty.Error.Code);
        Assert.Contains("空载荷", empty.Error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(outputPath));

        var missing = await useCase.ExecutePacketAsync(999, PayloadExportFormat.Hex, outputPath, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);

        // 原子写失败：目标路径是已存在目录 → 导出失败且不残留 .tmp。
        var payload = PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1100, 0, 0x18, Encoding.ASCII.GetBytes("ABC"));
        using var second = await CreateHostAsync("write.pcap", [(Start, payload)]);
        var blocked = Path.Combine(_workspace, "blocked-dir");
        Directory.CreateDirectory(blocked);
        var failed = await second.ExportPayloadUseCase().ExecutePacketAsync(1, PayloadExportFormat.Raw, blocked, CancellationToken.None);
        Assert.False(failed.IsSuccess);
        Assert.False(File.Exists(blocked + ".tmp"));
    }

    [Fact]
    public async Task FlowPayload_TcpDirections_Base64AndText_AndErrorBranches()
    {
        var request = Encoding.ASCII.GetBytes(RequestText);
        var response = Encoding.ASCII.GetBytes(ResponseText);
        var frames = new (DateTimeOffset, byte[])[]
        {
            (Start, PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, request)),
            (Start.AddMilliseconds(10), PcapFixture.TcpFrame(ServerIp, ClientIp, 80, 12345, 5000, 1000u + (uint)request.Length, 0x18, response)),
        };
        using var host = await CreateHostAsync("flow.pcap", frames);
        var flows = await host.ListFlowsUseCase().ExecuteAsync(1, CancellationToken.None);
        Assert.True(flows.IsSuccess);
        var flowId = Assert.Single(flows.Value!).FlowId;
        var useCase = host.ExportPayloadUseCase();

        var forwardPath = Path.Combine(_workspace, "forward.txt");
        var forward = await useCase.ExecuteFlowAsync(1, flowId, FlowDirection.Forward, 1024 * 1024, PayloadExportFormat.Text, forwardPath, CancellationToken.None);
        Assert.True(forward.IsSuccess);
        var forwardDto = forward.Value!;
        Assert.Equal("flow", forwardDto.Target);
        Assert.Equal(flowId, forwardDto.TargetId);
        Assert.Equal("forward", forwardDto.Direction);
        Assert.Equal("text", forwardDto.Format);
        Assert.Equal(request.Length, forwardDto.PayloadBytes);
        Assert.Equal(RequestText, await File.ReadAllTextAsync(forwardPath, TestContext.Current.CancellationToken));

        var reversePath = Path.Combine(_workspace, "reverse.b64");
        var reverse = await useCase.ExecuteFlowAsync(1, flowId, FlowDirection.Reverse, 1024 * 1024, PayloadExportFormat.Base64, reversePath, CancellationToken.None);
        Assert.True(reverse.IsSuccess);
        Assert.Equal("reverse", reverse.Value!.Direction);
        Assert.Equal(Convert.ToBase64String(response) + "\n", await File.ReadAllTextAsync(reversePath, TestContext.Current.CancellationToken));

        var missing = await useCase.ExecuteFlowAsync(1, 999, FlowDirection.Forward, 1024, PayloadExportFormat.Raw, reversePath, CancellationToken.None);
        Assert.False(missing.IsSuccess);
        Assert.Equal("follow.flow.not_found", missing.Error!.Code);

        var badMax = await useCase.ExecuteFlowAsync(1, flowId, FlowDirection.Forward, 0, PayloadExportFormat.Raw, reversePath, CancellationToken.None);
        Assert.False(badMax.IsSuccess);
        Assert.Equal("app.payload.invalid_max", badMax.Error!.Code);

        var badSession = await useCase.ExecuteFlowAsync(0, flowId, FlowDirection.Forward, 1024, PayloadExportFormat.Raw, reversePath, CancellationToken.None);
        Assert.False(badSession.IsSuccess);
        Assert.Equal("app.payload.invalid_session", badSession.Error!.Code);

        // 仅单向帧的流：反方向无载荷 → app.payload.empty。
        var onlyRequest = PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, request);
        using var oneWay = await CreateHostAsync("oneway.pcap", [(Start, onlyRequest)]);
        var oneFlow = Assert.Single((await oneWay.ListFlowsUseCase().ExecuteAsync(1, CancellationToken.None)).Value!);
        var empty = await oneWay.ExportPayloadUseCase().ExecuteFlowAsync(1, oneFlow.FlowId, FlowDirection.Reverse, 1024, PayloadExportFormat.Raw, reversePath, CancellationToken.None);
        Assert.False(empty.IsSuccess);
        Assert.Equal("app.payload.empty", empty.Error!.Code);
    }

    [Fact]
    public async Task FlowPayload_Udp_ConcatenatesDatagramsPerDirection()
    {
        var frames = new (DateTimeOffset, byte[])[]
        {
            (Start, PcapFixture.UdpFrame(ClientIp, ServerIp, 53000, 53, Encoding.ASCII.GetBytes("aa"))),
            (Start.AddMilliseconds(5), PcapFixture.UdpFrame(ClientIp, ServerIp, 53000, 53, Encoding.ASCII.GetBytes("bb"))),
        };
        using var host = await CreateHostAsync("udp.pcap", frames);
        var flowId = Assert.Single((await host.ListFlowsUseCase().ExecuteAsync(1, CancellationToken.None)).Value!).FlowId;

        var rawPath = Path.Combine(_workspace, "udp.bin");
        var exported = await host.ExportPayloadUseCase().ExecuteFlowAsync(1, flowId, FlowDirection.Forward, 1024, PayloadExportFormat.Raw, rawPath, CancellationToken.None);
        Assert.True(exported.IsSuccess);
        Assert.Equal(4, exported.Value!.PayloadBytes);
        Assert.Equal("aabb", await File.ReadAllTextAsync(rawPath, TestContext.Current.CancellationToken));
    }

    private async Task<TestHost> CreateHostAsync(string fileName, IReadOnlyList<(DateTimeOffset Timestamp, byte[] Frame)> frames)
    {
        var pcapPath = Path.Combine(_workspace, fileName);
        await File.WriteAllBytesAsync(pcapPath, PcapFixture.BuildPcap(frames));
        var host = new TestHost();
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, fileName, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return host;
    }

    private static async Task<byte[]> CaptureAsync(Func<Stream, Task> write)
    {
        using var stream = new MemoryStream();
        await write(stream);
        return stream.ToArray();
    }
}
