namespace NetLens.Services.Tests;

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
    public async Task ListTools_ReturnsCatalogWithTenImplemented()
    {
        using var host = new TestHost();
        var tools = await host.ListToolsUseCase().ExecuteAsync(CancellationToken.None);

        Assert.True(tools.IsSuccess);
        Assert.Equal(37, tools.Value!.Count);
        Assert.Equal(10, tools.Value.Count(tool => tool.Implemented));
        Assert.Contains(tools.Value, tool => tool.Id == "checksum" && tool.Implemented);
        Assert.Contains(tools.Value, tool => tool.Id == "sni" && !tool.Implemented);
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
    public async Task RunTool_PlannedTool_ExplainsItIsNotImplemented()
    {
        using var host = new TestHost();
        var result = await host.RunToolUseCase().ExecuteAsync("sni", "16030100", CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("规划中", result.Error.Message, StringComparison.Ordinal);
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
