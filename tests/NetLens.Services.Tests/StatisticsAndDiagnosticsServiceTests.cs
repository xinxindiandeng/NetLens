namespace NetLens.Services.Tests;

using System.Text.Json;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Diagnostics;
using NetLens.Services.Statistics;
using Xunit;

/// <summary><see cref="StatisticsService"/> 服务行为：会话聚合、排行与对话矩阵。</summary>
public sealed class StatisticsServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public StatisticsServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public async Task SessionStatistics_AggregatesCountsRankingsAndLengthBuckets()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "stats.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(10), PcapFixture.DnsQueryFrame()),
        ]));
        var handle = await host.Sessions.ImportAsync(path, "stats", ct);
        var service = new StatisticsService(host.Store);

        var result = await service.GetSessionStatisticsAsync(handle.SessionId, ct);

        Assert.True(result.IsSuccess);
        var stats = result.Value!;
        Assert.Equal(handle.SessionId, stats.SessionId);
        Assert.Equal("stats", stats.SessionName);
        Assert.Equal(2, stats.PacketCount);
        Assert.Equal(stats.PacketCount, stats.Inbound + stats.Outbound + stats.UnknownDirection);
        Assert.Equal(2, stats.Passed + stats.Blocked + stats.Modified + stats.Dropped);
        Assert.Equal(stats.PacketsWithExperts, stats.RiskyPackets);
        Assert.True(stats.CapturedBytes > 0);
        Assert.True(stats.OriginalBytes >= stats.CapturedBytes);
        Assert.NotEmpty(stats.Protocols);
        Assert.NotEmpty(stats.Applications);
        Assert.NotEmpty(stats.TopSources);
        Assert.NotEmpty(stats.TopDestinations);
        Assert.Equal(7, stats.LengthBuckets.Count);
        Assert.Equal(2, stats.LengthBuckets.Sum(static bucket => bucket.Packets));
        Assert.Equal(stats.CapturedBytes, stats.LengthBuckets.Sum(static bucket => bucket.Bytes));
    }

    [Fact]
    public async Task ConversationMatrix_GroupsDirectedEndpointPairs()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        var path = Path.Combine(_workspace, "matrix.pcap");
        var http = PcapFixture.HttpGetFrame();
        File.WriteAllBytes(path, PcapFixture.BuildPcap(
        [
            (start, http),
            (start.AddMilliseconds(1), http),
        ]));
        var handle = await host.Sessions.ImportAsync(path, "matrix", ct);
        var service = new StatisticsService(host.Store);

        var result = await service.GetConversationMatrixAsync(handle.SessionId, ct);

        Assert.True(result.IsSuccess);
        var cell = Assert.Single(result.Value!.Cells);
        Assert.Equal(2, cell.Packets);
        Assert.True(cell.Bytes > 0);
        Assert.Equal(["10.0.0.1:12345", "10.0.0.2:80"], result.Value.Nodes.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task InvalidOrMissingSession_ReturnsStructuredErrors()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var service = new StatisticsService(host.Store);

        var invalid = await service.GetSessionStatisticsAsync(0, ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal(ErrorKind.Validation, invalid.Error!.Kind);
        Assert.Equal("stats.invalid_session", invalid.Error.Code);

        var missing = await service.GetSessionStatisticsAsync(123456, ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("stats.session_not_found", missing.Error.Code);

        var missingMatrix = await service.GetConversationMatrixAsync(123456, ct);
        Assert.False(missingMatrix.IsSuccess);
        Assert.Equal("stats.session_not_found", missingMatrix.Error!.Code);
    }
}

/// <summary><see cref="DiagnosticsService"/> 服务行为：日志查询/订阅、故障队列、诊断包与崩溃报告。</summary>
public sealed class DiagnosticsServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public DiagnosticsServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public void QueryLogs_FiltersByLevelCategorySourceIdentifiersAndText()
    {
        var logs = new RingBufferLogSink(capacity: 64, minLevel: LogLevel.Trace);
        var at = new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero);
        logs.Write(new LogEntry(at, LogLevel.Info, "NetLens.Capture", "CAP-1001", "capture started", SessionId: 5, FlowId: 11, PacketId: 21));
        logs.Write(new LogEntry(at.AddSeconds(1), LogLevel.Warn, "NetLens.Storage", "STO-2001", "write retry", SessionId: 6, FlowId: 12, PacketId: 22));
        logs.Write(new LogEntry(at.AddSeconds(2), LogLevel.Error, "NetLens.Capture", "CAP-3001", "capture failed: timeout", SessionId: 5, FlowId: 11, PacketId: 22));
        var service = new DiagnosticsService(logs);

        Assert.Equal(3, service.QueryLogs(new LogQuery()).Count);
        Assert.Equal(["STO-2001", "CAP-3001"], Array.ConvertAll(
            [.. service.QueryLogs(new LogQuery(MinLevel: LogLevel.Warn))],
            static entry => entry.EventId));
        Assert.Single(service.QueryLogs(new LogQuery(CategoryPrefix: "netlens.storage")));
        Assert.Equal("CAP-3001", Assert.Single(service.QueryLogs(new LogQuery(Source: "CAP-3"))).EventId);
        Assert.Equal(2, service.QueryLogs(new LogQuery(Source: "capture")).Count);
        Assert.Single(service.QueryLogs(new LogQuery(SessionId: 6)));
        Assert.Single(service.QueryLogs(new LogQuery(FlowId: 12)));
        Assert.Equal(2, service.QueryLogs(new LogQuery(PacketId: 22)).Count);
        Assert.Equal("STO-2001", Assert.Single(service.QueryLogs(new LogQuery(Text: "retry"))).EventId);
        Assert.Single(service.QueryLogs(new LogQuery(Max: 1)));
    }

    [Fact]
    public async Task Faults_AreCappedAndReturnedNewestFirst()
    {
        var service = new DiagnosticsService(new RingBufferLogSink());
        var ct = TestContext.Current.CancellationToken;
        var at = DateTimeOffset.UnixEpoch;

        for (var i = 0; i < 260; i++)
        {
            await service.RecordFaultAsync(new FaultEvent(Guid.NewGuid(), at.AddSeconds(i), "Cat", "DIAG-3001", $"fault-{i}"), ct);
        }

        var faults = service.QueryFaults(max: 500);
        Assert.Equal(256, faults.Count);
        Assert.Equal("fault-259", faults[0].Message);
        Assert.Equal("fault-4", faults[^1].Message);
        Assert.Equal(10, service.QueryFaults(max: 10).Count);
        Assert.Single(service.QueryFaults(max: 0));
        Assert.Empty(service.GetModuleHealth());
    }

    [Fact]
    public void SubscribeLogs_ForwardsMatchingEntries_IsolatesThrowingHandler_AndUnsubscribes()
    {
        var logs = new RingBufferLogSink(capacity: 16, minLevel: LogLevel.Trace);
        var service = new DiagnosticsService(logs);
        var at = DateTimeOffset.UnixEpoch;
        var received = new List<LogEntry>();

        var subscription = service.SubscribeLogs(LogLevel.Warn, entry =>
        {
            received.Add(entry);
            throw new InvalidOperationException("handler must not break logging");
        });
        logs.Write(new LogEntry(at, LogLevel.Info, "Cat", "CAP-1001", "info"));
        logs.Write(new LogEntry(at, LogLevel.Warn, "Cat", "CAP-2001", "warn"));
        Assert.Single(received);
        Assert.Equal("CAP-2001", received[0].EventId);

        subscription.Dispose();
        logs.Write(new LogEntry(at, LogLevel.Error, "Cat", "CAP-3001", "error"));
        Assert.Single(received);
        Assert.Equal(3, logs.Count);
    }

    [Fact]
    public async Task ExportDiagnostics_WritesJsonAtomically_AndRespectsRedaction()
    {
        var logs = new RingBufferLogSink(capacity: 64, minLevel: LogLevel.Trace);
        logs.Write(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "NetLens.Capture", "CAP-3001", "secret payload text"));
        var service = new DiagnosticsService(logs);
        var ct = TestContext.Current.CancellationToken;
        var redactedPath = Path.Combine(_workspace, "diag-redacted.json");
        var plainPath = Path.Combine(_workspace, "diag-plain.json");

        var redacted = await service.ExportDiagnosticsAsync(new DiagnosticsExportOptions(), redactedPath, ct);
        Assert.True(redacted.IsSuccess);
        Assert.Equal(Path.GetFullPath(redactedPath), redacted.Value!.Path);
        Assert.True(redacted.Value.Bytes > 0);
        Assert.Equal(1, redacted.Value.LogCount);
        Assert.Equal(0, redacted.Value.ModuleCount);
        var redactedText = await File.ReadAllTextAsync(redactedPath, ct);
        Assert.Contains("\"format\": \"netlens.diagnostics/1\"", redactedText, StringComparison.Ordinal);
        Assert.DoesNotContain("secret payload text", redactedText, StringComparison.Ordinal);
        using (var document = JsonDocument.Parse(redactedText))
        {
            var log = document.RootElement.GetProperty("logs")[0];
            Assert.Equal(JsonValueKind.Null, log.GetProperty("message").ValueKind);
            Assert.Equal("CAP-3001", log.GetProperty("eventId").GetString());
        }

        var plain = await service.ExportDiagnosticsAsync(
            new DiagnosticsExportOptions(RedactPayload: false, IncludeSessionSample: true),
            plainPath,
            ct);
        Assert.True(plain.IsSuccess);
        var plainText = await File.ReadAllTextAsync(plainPath, ct);
        Assert.Contains("secret payload text", plainText, StringComparison.Ordinal);

        var emptyPath = await service.ExportDiagnosticsAsync(new DiagnosticsExportOptions(), "  ", ct);
        Assert.False(emptyPath.IsSuccess);
        Assert.Equal("diagnostics.empty_path", emptyPath.Error!.Code);
    }

    [Fact]
    public async Task ExportCrashReport_ProducesMarkdownWithMetadataAndRecentLogs()
    {
        var logs = new RingBufferLogSink(capacity: 64, minLevel: LogLevel.Trace);
        logs.Write(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "NetLens.Capture", "CAP-3001", "boom"));
        var service = new DiagnosticsService(logs);
        var ct = TestContext.Current.CancellationToken;
        var fatal = new FaultEvent(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "NetLens.UI", "UI-3001", "unhandled", "InvalidOperationException", 9);

        var report = await service.ExportCrashReportAsync(fatal, ct);

        Assert.Contains("# NetLens 崩溃报告", report, StringComparison.Ordinal);
        Assert.Contains("UI-3001", report, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", report, StringComparison.Ordinal);
        Assert.Contains("unhandled", report, StringComparison.Ordinal);
        Assert.Contains("## 最近日志", report, StringComparison.Ordinal);
        Assert.Contains("boom", report, StringComparison.Ordinal);
        Assert.Contains("宿主", report, StringComparison.Ordinal);
    }
}
