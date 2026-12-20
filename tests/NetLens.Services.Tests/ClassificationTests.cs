namespace NetLens.Services.Tests;

using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ClassificationTests : IDisposable
{
    private static readonly byte[] ClientIp = [10, 0, 0, 1];
    private static readonly byte[] ServerIp = [10, 0, 0, 2];
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public ClassificationTests() => Directory.CreateDirectory(_workspace);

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
    public async Task ClassifyPacket_HttpWithAuthorization_FlagsHighRiskAndColor()
    {
        using var host = new TestHost();
        var sessionId = await ImportAsync(host, "auth");
        Assert.True(sessionId > 0);

        var classified = await host.Classification.ClassifyPacketAsync(1, CancellationToken.None);
        Assert.Equal("web", classified.Result.PrimaryCategory);
        Assert.Equal(ProtocolId.Http1, classified.Result.Protocol);
        Assert.Equal(RiskLevel.High, classified.Result.Risk);
        Assert.Contains("cleartext-credentials", classified.Result.RiskTags);
        Assert.NotNull(classified.Color);
        Assert.Equal("#E8F5E9", classified.Color!.Background);
        Assert.Contains(classified.Experts, item => item.Id == "classification.cleartext-credentials" && item.Severity == ExpertSeverity.Warn);
    }

    [Fact]
    public async Task PacketDetail_IncludesClassificationColorAndRiskExperts()
    {
        using var host = new TestHost();
        _ = await ImportAsync(host, "auth");

        var detail = await host.DetailUseCase().ExecuteAsync(1, CancellationToken.None);
        Assert.True(detail.IsSuccess);
        var classification = detail.Value!.Classification;
        Assert.NotNull(classification);
        Assert.Equal("web", classification!.PrimaryCategory);
        Assert.Equal(RiskLevel.High, classification.Risk);
        Assert.Equal("#E8F5E9", classification.ColorBackground);
        Assert.NotEmpty(classification.Evidence);
        Assert.Contains(detail.Value.Experts, item => item.Id == "classification.cleartext-credentials");
    }

    [Fact]
    public async Task ClassifyPacket_CleanHttp_NoRisk()
    {
        using var host = new TestHost();
        var pcapPath = WritePcap("clean.pcap", "GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n");
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, "clean", CancellationToken.None);
        Assert.True(imported.IsSuccess);

        var classified = await host.Classification.ClassifyPacketAsync(1, CancellationToken.None);
        Assert.Equal("web", classified.Result.PrimaryCategory);
        Assert.Equal(RiskLevel.None, classified.Result.Risk);
        Assert.Empty(classified.Experts);
        Assert.NotNull(classified.Color);
        Assert.Equal("#E8F5E9", classified.Color!.Background);
    }

    [Fact]
    public async Task ClassifyPacket_MissingPacket_ThrowsNotFound()
    {
        using var host = new TestHost();
        _ = await ImportAsync(host, "auth");

        var ex = await Assert.ThrowsAsync<NetLensException>(() => host.Classification.ClassifyPacketAsync(999, CancellationToken.None));
        Assert.Equal(ErrorKind.NotFound, ex.Error.Kind);
        Assert.Equal("classification.packet.not_found", ex.Error.Code);
    }

    private async Task<long> ImportAsync(TestHost host, string name)
    {
        var pcapPath = WritePcap($"{name}.pcap", "GET /secret HTTP/1.1\r\nHost: example.com\r\nAuthorization: Basic dXNlcjpwYXNz\r\n\r\n");
        var imported = await host.ImportUseCase().ExecuteAsync(pcapPath, name, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        return imported.Value!.SessionId;
    }

    private string WritePcap(string fileName, string httpPayload)
    {
        var frame = PcapFixture.TcpFrame(ClientIp, ServerIp, 12345, 80, 1000, 0, 0x18, Encoding.ASCII.GetBytes(httpPayload));
        var path = Path.Combine(_workspace, fileName);
        File.WriteAllBytes(path, PcapFixture.BuildPcap([(Start, frame)]));
        return path;
    }
}
