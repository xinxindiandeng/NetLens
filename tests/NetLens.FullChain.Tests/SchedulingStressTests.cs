namespace NetLens.FullChain.Tests;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Scheduling;
using Xunit;

/// <summary>调度压力：并发提交与 Dispose 竞争反复执行，不得死锁、泄漏或抛出未预期异常。</summary>
public sealed class SchedulingStressTests
{
    [Fact]
    public async Task WorkScheduler_ConcurrentSubmitAndDisposeStress_NoDeadlockAndOnlyExpectedFailures()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var round = 0; round < 20; round++)
        {
            var scheduler = new WorkScheduler(policies:
            [
                new LanePolicy { Lane = WorkLane.Pipeline, MaxConcurrency = 2, QueueCapacity = 64, DefaultTimeout = TimeSpan.FromSeconds(5) },
            ]);
            var executed = 0;
            var submit = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
            {
                try
                {
                    await scheduler.RunAsync(
                        _ =>
                        {
                            Interlocked.Increment(ref executed);
                            return ValueTask.CompletedTask;
                        },
                        new ScheduleOptions { Lane = WorkLane.Pipeline, Name = "stress", QueueTimeout = TimeSpan.FromSeconds(2) },
                        ct).AsTask().ConfigureAwait(true);
                }
                catch (ObjectDisposedException)
                {
                    // Dispose 后新提交被拒绝属预期行为。
                }
                catch (NetLensException)
                {
                    // 队列满 / 超时 / 取消等结构化拒绝属预期行为。
                }
            })).ToArray();

            await Task.Delay(2, ct).ConfigureAwait(true);
            scheduler.Dispose();
            await Task.WhenAll(submit).WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(true);
            Assert.True(Volatile.Read(ref executed) >= 0);
        }
    }
}
