namespace NetLens.FullChain.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Services.Filtering;
using Xunit;

/// <summary>
/// 过滤器安全 / 并发 / 性能：深嵌套与超长输入不得导致栈溢出或长时间占用；并发编译必须线程安全；
/// 热路径并发求值的分配与延迟保持有界（审计项 AUD-09 / AUD-10）。
/// </summary>
public sealed class FilterAndConcurrencyTests
{
    [Fact]
    public void FilterCompiler_DeepNestingAndOversizedInput_ReturnStructuredErrors_WithoutCrash()
    {
        var service = new FilterSearchService();

        // 递归下降解析器必须有深度上限：2000 层括号不得触发 StackOverflowException（进程级崩溃）。
        var deep = new string('(', 2000) + "tcp" + new string(')', 2000);
        var deepResult = service.Compile(deep);
        Assert.False(deepResult.IsSuccess);
        Assert.Equal("filter.too_deep", deepResult.Error!.Code);

        // 连续 not 走 ParseNot 递归，同样受深度上限保护。
        var deepNot = string.Concat(Enumerable.Repeat("not ", 500)) + "tcp";
        var notResult = service.Compile(deepNot);
        Assert.False(notResult.IsSuccess);
        Assert.Equal("filter.too_deep", notResult.Error!.Code);

        // 超长输入（> 16 KiB）直接拒绝，避免词法/缓存被大输入拖垮。
        var longExpr = "tcp.port == 80 or " + new string('x', 17_000);
        var longResult = service.Compile(longExpr);
        Assert.False(longResult.IsSuccess);
        Assert.Equal("filter.too_long", longResult.Error!.Code);

        // 边界内仍正常编译。
        var ok = service.Compile(new string('(', 16) + "tcp" + new string(')', 16));
        Assert.True(ok.IsSuccess, ok.Error?.Message);

        var invalidRegex = service.Compile("http.request.uri matches \"[\"");
        Assert.False(invalidRegex.IsSuccess);
        Assert.Equal("filter.regex", invalidRegex.Error!.Code);
    }

    [Fact]
    public void FilterCompiler_ParallelDistinctExpressions_AreThreadSafe_AndDeterministic()
    {
        var service = new FilterSearchService();
        const int count = 96;
        var hits = new bool[count];
        var errors = new ConcurrentBag<string>();

        // 96 个互不相同的表达式同时冷编译：修复前共享同一个可变解析器实例会互相踩词法状态。
        Parallel.For(0, count, i =>
        {
            var port = 20_000 + i;
            var compiled = service.Compile($"tcp.port == {port}");
            if (!compiled.IsSuccess)
            {
                errors.Add($"{port}: {compiled.Error?.Code} {compiled.Error?.Message}");
                return;
            }

            var context = new FilterEvalContext(MakeRecord(port));
            hits[i] = compiled.Value!.Matches(in context);
        });

        Assert.Empty(errors);
        Assert.All(hits, Assert.True);
    }

    [Fact]
    public async Task FilterEvaluation_ConcurrentHotPath_AllocationsAndLatencyBounded()
    {
        var service = new FilterSearchService();
        var compiled = service.Compile("tcp.port == 443 or http or dns");
        Assert.True(compiled.IsSuccess, compiled.Error?.Message);
        var filter = compiled.Value!;
        var context = new FilterEvalContext(MakeRecord(443));

        const int workers = 4;
        const int iterations = 50_000;
        var hits = new int[workers];
        var allocations = new long[workers];
        var watch = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, workers).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                _ = filter.Matches(in context);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            var localHits = 0;
            for (var i = 0; i < iterations; i++)
            {
                if (filter.Matches(in context))
                {
                    localHits++;
                }
            }

            allocations[worker] = GC.GetAllocatedBytesForCurrentThread() - before;
            hits[worker] = localHits;
        }))).ConfigureAwait(true);
        watch.Stop();

        Assert.All(hits, hit => Assert.Equal(iterations, hit));
        var maxBytesPerOp = allocations.Max() / (double)iterations;
        PerfMetrics.Record(
            "filter-eval-concurrent",
            $"workers={workers} iterations={workers * iterations} totalMs={watch.Elapsed.TotalMilliseconds:F1} bytesPerOpMax={maxBytesPerOp:F2}");
        Assert.True(maxBytesPerOp < 128, $"filter evaluation allocates too much per op: {maxBytesPerOp:F1} B");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"concurrent filter evaluation too slow: {watch.Elapsed.TotalSeconds:F1}s");
    }

    private static PacketRecord MakeRecord(int destinationPort) => new()
    {
        Id = 1,
        SessionId = 1,
        Sequence = 1,
        Timestamp = DateTimeOffset.UnixEpoch,
        CapturedLength = 120,
        OriginalLength = 120,
        TopProtocol = ProtocolId.Ethernet,
        AppProtocol = ProtocolId.Http1,
        FlowKey = new FlowKey(
            ProtocolId.Tcp,
            IPAddress.Parse("10.0.0.1"),
            12345,
            IPAddress.Parse("10.0.0.2"),
            (ushort)destinationPort),
    };
}
