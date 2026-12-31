namespace NetLens.FullChain.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;
using NetLens.Modules.Storage;
using NetLens.Modules.Storage.Sqlite;
using NetLens.Services.Capture;
using NetLens.Services.Filtering;
using NetLens.Services.LocalServices;
using NetLens.Services.Query;
using NetLens.Services.Session;
using Xunit;

/// <summary>性能 / 运行效率 / GC 占用 / 延迟预算用例（阈值对 CI 慢机保持宽松，但能捕获数量级退化）。</summary>
public sealed class PerformanceAndGcTests
{
    [Fact]
    public void Dissection_HotPath_StaysWithinAllocationAndLatencyBudgets()
    {
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        var frame = FullChainData.HttpRequestFrame();
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        using var buffer = pool.Rent(frame, meta);
        Assert.True(buffer.RefCount == 1);

        for (var i = 0; i < 200; i++)
        {
            _ = pipeline.Run(buffer, i);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        const int iterations = 4000;
        var gen0Before = GC.CollectionCount(0);
        var gen1Before = GC.CollectionCount(1);
        var gen2Before = GC.CollectionCount(2);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var childTotal = 0;
        var flowTotal = 0;
        for (var i = 0; i < iterations; i++)
        {
            var result = pipeline.Run(buffer, i);
            childTotal += result.Root.Children.Count;
            flowTotal += result.FlowKey is null ? 0 : 1;
        }

        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        var bytesPerPacket = allocated / (double)iterations;
        var microsecondsPerPacket = watch.Elapsed.TotalMilliseconds * 1000 / iterations;
        var gen0 = GC.CollectionCount(0) - gen0Before;
        var gen1 = GC.CollectionCount(1) - gen1Before;
        var gen2 = GC.CollectionCount(2) - gen2Before;
        PerfMetrics.Record(
            "dissection",
            $"iterations={iterations} totalMs={watch.Elapsed.TotalMilliseconds:F1} usPerPacket={microsecondsPerPacket:F1} bytesPerPacket={bytesPerPacket:F0} gen0={gen0} gen1={gen1} gen2={gen2}");

        Assert.True(childTotal > 0);
        Assert.Equal(iterations, flowTotal);
        Assert.True(bytesPerPacket < 32 * 1024, $"dissection allocates too much: {bytesPerPacket:F0} B/packet");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"dissection too slow: {watch.Elapsed.TotalSeconds:F1}s for {iterations} packets");
        Assert.True(gen2 <= 4, $"dissection triggered too many gen2 GCs: {gen2}");
    }

    [Fact]
    public void FilterEvaluation_HotPath_AllocatesBoundedBytesAndMeetsLatencyBudget()
    {
        var service = new FilterSearchService();
        var compiled = service.Compile("http or dns");
        Assert.True(compiled.IsSuccess);
        var filter = compiled.Value!;
        var record = new PacketRecord
        {
            Id = 1,
            SessionId = 1,
            Sequence = 1,
            Timestamp = DateTimeOffset.UnixEpoch,
            CapturedLength = 120,
            OriginalLength = 120,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Http1,
            FlowKey = new FlowKey(ProtocolId.Tcp, System.Net.IPAddress.Parse("10.0.0.1"), 12345, System.Net.IPAddress.Parse("10.0.0.2"), 80),
        };
        var context = new FilterEvalContext(record);
        for (var i = 0; i < 2000; i++)
        {
            _ = filter.Matches(in context);
        }

        const int iterations = 200_000;
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var hits = 0;
        for (var i = 0; i < iterations; i++)
        {
            if (filter.Matches(in context))
            {
                hits++;
            }
        }

        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        var bytesPerMatch = allocated / (double)iterations;
        var nanosecondsPerMatch = watch.Elapsed.TotalMilliseconds * 1_000_000 / iterations;
        PerfMetrics.Record(
            "filter-eval",
            $"iterations={iterations} totalMs={watch.Elapsed.TotalMilliseconds:F1} nsPerMatch={nanosecondsPerMatch:F0} bytesPerMatch={bytesPerMatch:F2}");

        Assert.Equal(iterations, hits);
        Assert.True(bytesPerMatch < 64, $"filter match allocates too much: {bytesPerMatch:F1} B/op");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"filter evaluation too slow: {watch.Elapsed.TotalSeconds:F1}s");
    }

    [Fact]
    public async Task FullChainImportQuery_LargeCapture_MeetsThroughputMemoryAndBufferReleaseBudgets()
    {
        using var workspace = new TempWorkspace();
        const int packetCount = 900;
        var pcap = workspace.WriteFile("perf.pcap", FullChainData.BuildMixedPcap(packetCount));
        var ct = TestContext.Current.CancellationToken;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var baselineMemory = GC.GetTotalMemory(forceFullCollection: true);
        var metrics = await MeasureImportAndQueryAsync(workspace.DbPath, pcap, ct).ConfigureAwait(true);
        for (var i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        var afterMemory = GC.GetTotalMemory(forceFullCollection: true);
        var retained = afterMemory - baselineMemory;
        PerfMetrics.Record(
            "fullchain-import-query",
            $"packets={packetCount} importMs={metrics.ImportMs:F1} importBytesPerPacket={metrics.ImportAllocatedBytes / (double)packetCount:F0} queryMs={metrics.QueryMs:F1} queryBytesPerPacket={metrics.QueryAllocatedBytes / (double)packetCount:F0} importGen2={metrics.ImportGen2} queryGen2={metrics.QueryGen2} outstandingAfterImport={metrics.OutstandingAfterImport} retainedBytes={retained}");

        Assert.Equal(packetCount, metrics.PacketCount);
        Assert.Equal(packetCount, metrics.QueriedCount);
        Assert.Equal(0, metrics.OutstandingBuffers);
        Assert.True(metrics.ImportMs < 30_000, $"import too slow: {metrics.ImportMs:F0}ms for {packetCount} packets");
        Assert.True(metrics.QueryMs < 20_000, $"query too slow: {metrics.QueryMs:F0}ms for {packetCount} packets");
        Assert.True(metrics.ImportAllocatedBytes / (double)packetCount < 96 * 1024, $"import allocates too much: {metrics.ImportAllocatedBytes / (double)packetCount:F0} B/packet");
        Assert.True(metrics.QueryAllocatedBytes / (double)packetCount < 64 * 1024, $"query allocates too much: {metrics.QueryAllocatedBytes / (double)packetCount:F0} B/packet");
        Assert.True(metrics.ImportGen2 <= 6, $"import triggered too many gen2 GCs: {metrics.ImportGen2}");
        Assert.True(retained < 64 * 1024 * 1024, $"managed memory retained after dispose: {retained} bytes");
    }

    [Fact]
    public async Task LocalApi_ConcurrentLocalUsers_MeetsLatencyAndAllocationBudget()
    {
        using var api = new LocalApiService();
        var port = api.Start(0);
        var token = api.GenerateToken();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var ct = TestContext.Current.CancellationToken;

        for (var i = 0; i < 8; i++)
        {
            using var warmup = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/health");
            warmup.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
            using var response = await http.SendAsync(warmup, ct).ConfigureAwait(true);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        }

        const int clients = 16;
        const int requestsPerClient = 8;
        var latencies = new ConcurrentBag<double>();
        var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, clients).Select(async client =>
        {
            for (var i = 0; i < requestsPerClient; i++)
            {
                var started = Stopwatch.GetTimestamp();
                using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/api/v1/{(i % 2 == 0 ? "tools" : "health")}");
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(true);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
                latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
                Assert.Contains(i % 2 == 0 ? "\"count\":37" : "\"status\":\"ok\"", body, StringComparison.Ordinal);
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(true);
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        var ordered = latencies.OrderBy(static value => value).ToArray();
        var p50 = ordered[ordered.Length / 2];
        var p95 = ordered[(int)Math.Min(ordered.Length - 1, Math.Ceiling(ordered.Length * 0.95) - 1)];
        var max = ordered[^1];
        PerfMetrics.Record(
            "local-api-concurrent",
            $"clients={clients} requests={clients * requestsPerClient} totalMs={watch.Elapsed.TotalMilliseconds:F1} p50Ms={p50:F2} p95Ms={p95:F2} maxMs={max:F2} allocatedBytes={allocated} bytesPerRequest={allocated / (double)(clients * requestsPerClient):F0}");

        Assert.Equal(clients * requestsPerClient, ordered.Length);
        Assert.True(p95 < 1000, $"local API p95 latency too high: {p95:F1}ms");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"local API concurrent load too slow: {watch.Elapsed.TotalSeconds:F1}s");
        Assert.True(allocated < 128L * 1024 * 1024, $"local API allocated too much: {allocated} bytes");
    }

    [Fact]
    public async Task LocalApiAndMcp_SustainedConcurrentLoad_LatencyPercentilesAndGcBounded()
    {
        using var api = new LocalApiService();
        using var mcp = new McpServerService();
        var apiPort = api.Start(0);
        var mcpPort = mcp.Start(0);
        var token = api.GenerateToken();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var ct = TestContext.Current.CancellationToken;

        for (var i = 0; i < 8; i++)
        {
            using var warmup = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{apiPort}/api/v1/health");
            warmup.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
            using var response = await http.SendAsync(warmup, ct).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        const int clients = 16;
        const int requestsPerClient = 24;
        const int total = clients * requestsPerClient;
        var latencies = new ConcurrentBag<double>();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var gen0Before = GC.CollectionCount(0);
        var gen2Before = GC.CollectionCount(2);
        var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, clients).Select(async client =>
        {
            for (var i = 0; i < requestsPerClient; i++)
            {
                var started = Stopwatch.GetTimestamp();
                if ((client + i) % 4 == 3)
                {
                    using var content = new StringContent(
                        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"netlens_health\"}}",
                        Encoding.UTF8,
                        "application/json");
                    using var response = await http.PostAsync($"http://127.0.0.1:{mcpPort}/mcp", content, ct).ConfigureAwait(true);
                    var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Contains("netlens", body, StringComparison.Ordinal);
                    Assert.Contains("status", body, StringComparison.Ordinal);
                }
                else
                {
                    using var request = new HttpRequestMessage(
                        HttpMethod.Get,
                        $"http://127.0.0.1:{apiPort}/api/v1/{(i % 2 == 0 ? "tools" : "version")}");
                    request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
                    using var response = await http.SendAsync(request, ct).ConfigureAwait(true);
                    var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Contains(i % 2 == 0 ? "\"count\":37" : "\"version\":", body, StringComparison.Ordinal);
                }

                latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(true);
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;
        var gen0 = GC.CollectionCount(0) - gen0Before;
        var gen2 = GC.CollectionCount(2) - gen2Before;
        var ordered = latencies.OrderBy(static value => value).ToArray();
        var p50 = ordered[ordered.Length / 2];
        var p95 = ordered[(int)Math.Min(ordered.Length - 1, Math.Ceiling(ordered.Length * 0.95) - 1)];
        var p99 = ordered[(int)Math.Min(ordered.Length - 1, Math.Ceiling(ordered.Length * 0.99) - 1)];
        PerfMetrics.Record(
            "local-api-mcp-sustained",
            $"clients={clients} requests={total} totalMs={watch.Elapsed.TotalMilliseconds:F1} p50Ms={p50:F2} p95Ms={p95:F2} p99Ms={p99:F2} gen0={gen0} gen2={gen2} allocatedBytes={allocated} bytesPerRequest={allocated / (double)total:F0}");

        Assert.Equal(total, ordered.Length);
        Assert.True(p99 < 2000, $"sustained load p99 latency too high: {p99:F1}ms");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"sustained load too slow: {watch.Elapsed.TotalSeconds:F1}s");
        Assert.True(gen2 <= 10, $"sustained load triggered too many gen2 GCs: {gen2}");
        Assert.True(allocated / (double)total < 128 * 1024, $"sustained load allocates too much: {allocated / (double)total:F0} B/request");
    }

    private static async Task<ImportQueryMetrics> MeasureImportAndQueryAsync(string dbPath, string pcapPath, CancellationToken ct)
    {
        var pool = new PacketBufferPool();
        using var store = new SqliteSessionStore(dbPath, pool);
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        var registry = new CaptureSourceRegistry([new FileCaptureSourceFactory()]);
        var capture = new CaptureService(store, registry, pool, pipeline, new FlowTable());
        var query = new TrafficQueryService(store, pipeline);
        var exporter = new PcapngWriter(store);
        var sessions = new SessionService(store, capture, exporter, query: query);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var importGen2Before = GC.CollectionCount(2);
        var importAllocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var importWatch = Stopwatch.StartNew();
        var handle = await sessions.ImportAsync(pcapPath, "perf", ct).ConfigureAwait(true);
        importWatch.Stop();
        var importAllocated = GC.GetTotalAllocatedBytes(precise: true) - importAllocBefore;
        var importGen2 = GC.CollectionCount(2) - importGen2Before;
        var session = await store.GetSessionAsync(handle.SessionId, ct).ConfigureAwait(true);
        var outstandingAfterImport = pool.Outstanding;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var queryGen2Before = GC.CollectionCount(2);
        var queryAllocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var queryWatch = Stopwatch.StartNew();
        var queried = 0;
        long? afterSequence = null;
        while (true)
        {
            var pageCount = 0;
            await foreach (var packet in query.QueryPacketsAsync(new PacketQuery(handle.SessionId, AfterSequence: afterSequence, Limit: 500), ct).ConfigureAwait(true))
            {
                queried++;
                pageCount++;
                afterSequence = packet.Sequence;
                packet.Buffer?.Dispose();
            }

            if (pageCount < 500)
            {
                break;
            }
        }

        queryWatch.Stop();
        var queryAllocated = GC.GetTotalAllocatedBytes(precise: true) - queryAllocBefore;
        var queryGen2 = GC.CollectionCount(2) - queryGen2Before;
        return new ImportQueryMetrics(
            session?.PacketCount ?? -1,
            queried,
            importWatch.Elapsed.TotalMilliseconds,
            importAllocated,
            importGen2,
            queryWatch.Elapsed.TotalMilliseconds,
            queryAllocated,
            queryGen2,
            outstandingAfterImport,
            pool.Outstanding);
    }

    private readonly record struct ImportQueryMetrics(
        long PacketCount,
        int QueriedCount,
        double ImportMs,
        long ImportAllocatedBytes,
        int ImportGen2,
        double QueryMs,
        long QueryAllocatedBytes,
        int QueryGen2,
        long OutstandingAfterImport,
        long OutstandingBuffers);
}

internal static class PerfMetrics
{
    private static readonly object Gate = new();
    private static readonly string LogPath = ResolveLogPath();

    private static string ResolveLogPath()
    {
        var configured = Environment.GetEnvironmentVariable("NETLENS_PERF_LOG");
        return string.IsNullOrWhiteSpace(configured) ? Path.Combine(Path.GetTempPath(), "netlens-fullchain-metrics.log") : configured;
    }

    public static void Record(string name, string detail)
    {
        var line = $"{DateTimeOffset.UtcNow:O} [{Environment.MachineName}/{Environment.ProcessId}] {name}: {detail}";
        Console.WriteLine("[PERF] " + line);
        lock (Gate)
        {
            try
            {
                var directory = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 指标落盘失败不影响断言。
            }
        }
    }
}
