namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

/// <summary>工具箱用例与「带入当前包」Hex 抽取（TUL-1001）。</summary>
public sealed class ToolUseCaseTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ToolUseCaseTests() => Directory.CreateDirectory(_workspace);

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
    public async Task ListTools_ReturnsCatalogWithImplementedFlags()
    {
        using var host = new TestHost();
        var tools = await host.ListToolsUseCase().ExecuteAsync(CancellationToken.None);

        Assert.True(tools.IsSuccess);
        Assert.Equal(37, tools.Value!.Count);
        Assert.Equal(37, tools.Value.Count(tool => tool.Implemented));
        Assert.Contains(tools.Value, tool => tool.Id == "checksum" && tool.Implemented);
        Assert.Contains(tools.Value, tool => tool.Id == "sni" && tool.Implemented);
        Assert.Contains(tools.Value, tool => tool.Id == "doh" && tool.Implemented);
    }

    [Fact]
    public async Task RunTool_InvalidInput_ReturnsValidationWithChineseReason()
    {
        using var host = new TestHost();
        var result = await host.RunToolUseCase().ExecuteAsync("ipv4", "zz", CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("app.tool.invalid_input", result.Error.Code);
        Assert.Contains("非十六进制", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunTool_UnknownTool_ReturnsValidationWithChineseReason()
    {
        using var host = new TestHost();
        var result = await host.RunToolUseCase().ExecuteAsync("nope", "x", CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("未知工具", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PacketHex_ReturnsFirstPacketBytes()
    {
        using var host = new TestHost();
        await ImportAsync(host);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var hex = await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None);

        Assert.True(hex.IsSuccess);
        Assert.False(hex.Value!.Truncated);
        Assert.True(hex.Value.TotalBytes > 0);
        Assert.Contains("45 00", hex.Value.Hex, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PacketHex_TruncatesLongPacket()
    {
        using var host = new TestHost();
        await ImportAsync(host);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var hex = await host.PacketHexUseCase().ExecuteAsync(row.Id, 8, CancellationToken.None);

        Assert.True(hex.IsSuccess);
        Assert.True(hex.Value!.Truncated);
        Assert.Equal(8 * 3 - 1, hex.Value.Hex.Length);
    }

    [Fact]
    public async Task PacketHex_TransportPayload_DropsLinkIpAndTransportHeaders()
    {
        using var host = new TestHost();
        await ImportAsync(host);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var payload = await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None, ByteViewSource.TransportPayload);

        Assert.True(payload.IsSuccess);
        Assert.False(payload.Value!.Unavailable);
        Assert.Equal(ByteViewSource.TransportPayload, payload.Value.Source);
        // 载荷就是 HTTP 报文本身：不再以 IP 首字节 45 00 开头
        Assert.StartsWith("47 45 54", payload.Value.Hex, StringComparison.Ordinal);
        Assert.Contains("载荷起点", payload.Value.SourceNote!, StringComparison.Ordinal);
        // 载荷来源下分区窗口自己从 0 开始，整段都是应用层
        var region = Assert.Single(payload.Value.Regions!);
        Assert.Equal(ByteRegionKind.App, region.Kind);
        Assert.Equal(0, region.Offset);
        Assert.Equal(payload.Value.TotalBytes, region.Length);
    }

    [Fact]
    public async Task PacketHex_UnavailableSource_ReturnsReasonWithoutBytes()
    {
        using var host = new TestHost();
        await ImportAsync(host);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var stream = await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None, ByteViewSource.ReassembledStream);

        // 单包 TCP 流：重组流来源可用，正文字节 = HTTP 载荷，并带「本包」贡献分区。
        Assert.True(stream.IsSuccess);
        Assert.False(stream.Value!.Unavailable);
        Assert.StartsWith("47 45 54", stream.Value.Hex, StringComparison.Ordinal);
        Assert.Contains("流内偏移", stream.Value.SourceNote!, StringComparison.Ordinal);
        Assert.Equal(0, stream.Value.FocusOffset);
        var contribution = Assert.Single(stream.Value.Regions!);
        Assert.Equal(ByteRegionKind.PacketContribution, contribution.Kind);
        Assert.Equal(0, contribution.Offset);

        // §24.2 B4：不可用来源给原因，不显示伪数据（明文来源在未解密时不可用）。
        var unavailable = await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None, ByteViewSource.DecryptedAppLayer);
        Assert.True(unavailable.IsSuccess);
        Assert.True(unavailable.Value!.Unavailable);
        Assert.Empty(unavailable.Value.Hex);
        Assert.Equal(0, unavailable.Value.TotalBytes);
        Assert.Contains("明文", unavailable.Value.SourceNote!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PacketHex_MarksEthernetPadding_AfterDeclaredIpLength()
    {
        // 以太网最小帧补齐（§24.2（4））：IP 报文声明长度之后的字节单独切成填充区，应用层不被撑到帧尾
        using var host = new TestHost();
        var pcapPath = Path.Combine(_workspace, "padding.pcap");
        var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        var frame = PcapFixture.HttpGetFrame();
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap([(start, [.. frame, 0, 0, 0, 0])]));
        Assert.True((await host.ImportUseCase().ExecuteAsync(pcapPath, "padding", CancellationToken.None)).IsSuccess);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var hex = await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None);

        Assert.True(hex.IsSuccess);
        var regions = hex.Value!.Regions!;
        var padding = Assert.Single(regions, region => region.Kind == ByteRegionKind.Padding);
        Assert.Equal(4, padding.Length);
        Assert.Equal(hex.Value.TotalBytes - 4, padding.Offset);
        Assert.Equal(ByteRegionKind.App, regions[regions.Count - 2].Kind);
    }

    [Fact]
    public async Task PacketHex_Offset_ReturnsWindowAndClampsToLength()
    {
        // §24.2（10）按窗口分页：offset 起取 maxBytes 字节，越界夹到末尾（空窗口、不再截断）
        using var host = new TestHost();
        await ImportAsync(host);

        var row = Assert.Single((await host.QueryUseCase().ExecuteAsync(1, null, 1, null, CancellationToken.None)).Value!.Items);
        var total = (await host.PacketHexUseCase().ExecuteAsync(row.Id, 2048, CancellationToken.None)).Value!;

        var window = await host.PacketHexUseCase().ExecuteAsync(row.Id, 8, CancellationToken.None, ByteViewSource.RawFrame, 16);
        Assert.True(window.IsSuccess);
        Assert.Equal(16, window.Value!.Offset);
        Assert.Equal(8 * 3 - 1, window.Value.Hex.Length);
        Assert.Equal(total.Hex.Substring(16 * 3, 8 * 3 - 1), window.Value.Hex);
        Assert.True(window.Value.Truncated);

        var tail = await host.PacketHexUseCase().ExecuteAsync(row.Id, 8, CancellationToken.None, ByteViewSource.RawFrame, total.TotalBytes + 100);
        Assert.True(tail.IsSuccess);
        Assert.Equal(total.TotalBytes, tail.Value!.Offset);
        Assert.Empty(tail.Value.Hex);
        Assert.False(tail.Value.Truncated);
    }

    [Fact]
    public async Task PacketHex_UnknownPacket_ReturnsNotFound()
    {
        using var host = new TestHost();
        var hex = await host.PacketHexUseCase().ExecuteAsync(999999, 64, CancellationToken.None);

        Assert.False(hex.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, hex.Error!.Kind);
    }

    private async Task ImportAsync(TestHost host)
    {
        var pcapPath = Path.Combine(_workspace, "tools.pcap");
        var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap([(start, PcapFixture.HttpGetFrame())]));
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, "tools", CancellationToken.None);
        Assert.True(imported.IsSuccess);
    }
}
