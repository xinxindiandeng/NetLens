namespace NetLens.Services.Tests;

using NetLens.Kernel.Primitives;
using Xunit;

public sealed class FilterQueryTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public FilterQueryTests() => Directory.CreateDirectory(_workspace);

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
    public async Task Query_WithFilter_ReturnsOnlyMatchingPackets()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, "filter");

        var http = await host.QueryUseCase().ExecuteAsync(sessionId, null, 10, "http", CancellationToken.None);
        Assert.True(http.IsSuccess);
        Assert.Equal(new long[] { 1, 3 }, http.Value!.Items.Select(row => row.Sequence).ToArray());
        Assert.False(http.Value.HasMore);

        var udp = await host.QueryUseCase().ExecuteAsync(sessionId, null, 10, "udp", CancellationToken.None);
        Assert.True(udp.IsSuccess);
        Assert.Equal(2, Assert.Single(udp.Value!.Items).Sequence);

        var composed = await host.QueryUseCase().ExecuteAsync(
            sessionId, null, 10, "tcp.port == 80 && http.request.method == \"GET\"", CancellationToken.None);
        Assert.True(composed.IsSuccess);
        Assert.Equal(2, composed.Value!.Items.Count);
    }

    [Fact]
    public async Task Query_WithFilter_PaginatesAfterFiltering()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, "filter-page");

        var first = await host.QueryUseCase().ExecuteAsync(sessionId, null, 1, "http", CancellationToken.None);
        Assert.True(first.IsSuccess);
        Assert.Equal(1, Assert.Single(first.Value!.Items).Sequence);
        Assert.True(first.Value.HasMore);
        Assert.Equal(1, first.Value.NextAfterSequence);

        var second = await host.QueryUseCase().ExecuteAsync(sessionId, first.Value.NextAfterSequence, 1, "http", CancellationToken.None);
        Assert.True(second.IsSuccess);
        Assert.Equal(3, Assert.Single(second.Value!.Items).Sequence);
        Assert.False(second.Value.HasMore);
    }

    [Fact]
    public async Task Query_InvalidFilter_ReturnsValidationFailureWithFilterCode()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, "filter-errors");

        var syntax = await host.QueryUseCase().ExecuteAsync(sessionId, null, 10, "tcp.port ==", CancellationToken.None);
        Assert.False(syntax.IsSuccess);
        Assert.Equal(ErrorKind.Validation, syntax.Error!.Kind);
        Assert.Equal("filter.syntax", syntax.Error.Code);

        var unknown = await host.QueryUseCase().ExecuteAsync(sessionId, null, 10, "no.such.field == 1", CancellationToken.None);
        Assert.False(unknown.IsSuccess);
        Assert.Equal("filter.unknown_field", unknown.Error!.Code);
    }

    [Fact]
    public async Task Query_WithFilter_WorksAgainstSqliteStore()
    {
        var dbPath = Path.Combine(_workspace, "filter.db");
        var pcapPath = Path.Combine(_workspace, "filter.pcap");
        var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
        ]));
        using (var first = new TestHost(databasePath: dbPath))
        {
            var imported = await first.ImportUseCase().ExecuteAsync(pcapPath, "sqlite-filter", CancellationToken.None);
            Assert.True(imported.IsSuccess);
        }

        using var second = new TestHost(databasePath: dbPath);
        var page = await second.QueryUseCase().ExecuteAsync(1, null, 10, "dns.qry.name contains \"example\"", CancellationToken.None);
        Assert.True(page.IsSuccess);
        Assert.Equal(2, Assert.Single(page.Value!.Items).Sequence);
    }

    private async Task<long> ImportAsync(TestHost host, string name)
    {
        var pcapPath = Path.Combine(_workspace, $"{name}.pcap");
        var start = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
            (start.AddMilliseconds(20), PcapFixture.HttpGetFrame()),
        ]));
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }
}
