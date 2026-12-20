namespace NetLens.Services.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class UseCaseTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public UseCaseTests() => Directory.CreateDirectory(_workspace);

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
    public async Task Import_EmptyPath_ReturnsValidationFailure()
    {
        using var host = new TestHost();
        var result = await host.ImportUseCase().ExecuteAsync("  ", null, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("app.import.empty_path", result.Error.Code);
    }

    [Fact]
    public async Task Query_PaginatesWithCursor()
    {
        var file = WriteThreePacketPcap();
        using var host = new TestHost();
        var imported = await host.ImportUseCase().ExecuteAsync(file, "paged", CancellationToken.None);
        Assert.True(imported.IsSuccess);

        var first = await host.QueryUseCase().ExecuteAsync(imported.Value!.SessionId, null, 2, CancellationToken.None);
        Assert.True(first.IsSuccess);
        Assert.Equal(2, first.Value!.Items.Count);
        Assert.True(first.Value.HasMore);
        Assert.Equal(2, first.Value.NextAfterSequence);

        var second = await host.QueryUseCase().ExecuteAsync(imported.Value.SessionId, first.Value.NextAfterSequence, 2, CancellationToken.None);
        Assert.True(second.IsSuccess);
        Assert.Single(second.Value!.Items);
        Assert.False(second.Value.HasMore);
    }

    [Fact]
    public async Task Detail_MissingPacket_ReturnsNotFound()
    {
        using var host = new TestHost();
        var result = await host.DetailUseCase().ExecuteAsync(999, CancellationToken.None);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Equal("app.packet.not_found", result.Error.Code);
    }

    [Fact]
    public async Task Detail_MapsProtocolTreeAndFields()
    {
        var file = WriteThreePacketPcap();
        using var host = new TestHost();
        var imported = await host.ImportUseCase().ExecuteAsync(file, null, CancellationToken.None);
        Assert.True(imported.IsSuccess);

        var detail = await host.DetailUseCase().ExecuteAsync(1, CancellationToken.None);
        Assert.True(detail.IsSuccess);
        var dto = detail.Value!;
        Assert.Equal(ProtocolId.Http1, dto.AppProtocol);
        Assert.NotNull(dto.Root);
        Assert.Equal("eth", dto.Root!.FilterName);
        Assert.Contains(dto.Root.Children, child => child.FilterName == "ip");
    }

    [Fact]
    public async Task ListAndExport_ReportSessionAndFileSize()
    {
        var file = WriteThreePacketPcap();
        var exportPath = Path.Combine(_workspace, "exported.pcapng");
        using var host = new TestHost();
        var imported = await host.ImportUseCase().ExecuteAsync(file, "export-me", CancellationToken.None);
        Assert.True(imported.IsSuccess);

        var listed = await host.ListUseCase().ExecuteAsync(CancellationToken.None);
        Assert.True(listed.IsSuccess);
        Assert.Single(listed.Value!);
        Assert.Equal("export-me", listed.Value![0].Name);

        var exported = await host.ExportUseCase().ExecuteAsync(imported.Value!.SessionId, exportPath, CancellationToken.None);
        Assert.True(exported.IsSuccess);
        Assert.True(exported.Value!.ByteCount > 0);
        Assert.Equal(exportPath, exported.Value.OutputPath);
    }

    private string WriteThreePacketPcap()
    {
        var path = Path.Combine(_workspace, "three.pcap");
        var start = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var bytes = PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
            (start.AddMilliseconds(20), PcapFixture.HttpGetFrame()),
        ]);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
