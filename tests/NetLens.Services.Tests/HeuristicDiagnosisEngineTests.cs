namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Ai;
using Xunit;

/// <summary>离线启发式诊断（M13 最小骨架）：阈值命中、等级排序、无发现时的结论。</summary>
public sealed class HeuristicDiagnosisEngineTests
{
    [Fact]
    public void Diagnose_ReportsRetransmitResetAndServerError()
    {
        var flow = Flow(metrics: new FlowMetrics(Retransmissions: 20, Resets: 2, RttMs: 420), packets: 100);
        var exchanges = new[]
        {
            ExchangeWithStatus(500),
            ExchangeWithStatus(503),
        };

        var diagnosis = new HeuristicDiagnosisEngine().Diagnose(flow, [], exchanges);

        Assert.True(diagnosis.HasFindings);
        Assert.Equal(ExpertSeverity.Error, diagnosis.Severity);
        Assert.Equal("http.5xx", diagnosis.Findings[0].Id);
        Assert.Contains(diagnosis.Findings, finding => finding.Id == "tcp.retransmit");
        Assert.Contains(diagnosis.Findings, finding => finding.Id == "tcp.rtt");
        Assert.Contains(diagnosis.Findings, finding => finding.Id == "tcp.reset");
        Assert.Contains("4 条规则", diagnosis.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnose_RespectsThresholdsAndExpertSeverityFilter()
    {
        var flow = Flow(metrics: new FlowMetrics(Retransmissions: 1, RttMs: 100), packets: 100);
        var experts = new[]
        {
            new ExpertInfo("dns.slow", "dns", ExpertSeverity.Note, "DNS 响应慢"),
            new ExpertInfo("tls.expired", "tls", ExpertSeverity.Warn, "证书已过期"),
        };

        var diagnosis = new HeuristicDiagnosisEngine().Diagnose(flow, experts, []);

        Assert.Equal(ExpertSeverity.Warn, diagnosis.Severity);
        Assert.Single(diagnosis.Findings);
        Assert.Equal("expert.tls.expired", diagnosis.Findings[0].Id);
        Assert.Contains("证书已过期", diagnosis.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnose_WithoutFindings_ReturnsCleanConclusion()
    {
        var diagnosis = new HeuristicDiagnosisEngine().Diagnose(Flow(new FlowMetrics(), packets: 10));

        Assert.False(diagnosis.HasFindings);
        Assert.Equal(ExpertSeverity.Chat, diagnosis.Severity);
        Assert.Contains("未命中离线规则", diagnosis.Summary, StringComparison.Ordinal);
    }

    private static FlowSnapshot Flow(FlowMetrics metrics, long packets) =>
        new(
            Id: 7,
            Key: new FlowKey(ProtocolId.Tcp, System.Net.IPAddress.Loopback, 1234, System.Net.IPAddress.Loopback, 80),
            State: FlowState.Closed,
            Application: ProtocolId.Http1,
            StartAt: DateTimeOffset.UnixEpoch,
            LastAt: DateTimeOffset.UnixEpoch.AddSeconds(1),
            Packets: packets,
            BytesUp: 1024,
            BytesDown: 2048,
            Metrics: metrics);

    private static Exchange ExchangeWithStatus(int status) => new()
    {
        Id = status,
        FlowId = 7,
        Request = new HttpRequestData(
            "GET",
            "http",
            "example.com",
            "/",
            string.Empty,
            "HTTP/1.1",
            new HttpHeaders(),
            BodyPayload.Empty,
            DateTimeOffset.UnixEpoch),
        Response = new HttpResponseData(
            status,
            "Error",
            "HTTP/1.1",
            new HttpHeaders(),
            BodyPayload.Empty,
            DateTimeOffset.UnixEpoch,
            IsComplete: true),
    };
}
