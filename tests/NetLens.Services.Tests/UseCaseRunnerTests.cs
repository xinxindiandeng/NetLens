namespace NetLens.Services.Tests;

using NetLens.Application.Common;
using NetLens.Kernel.Primitives;
using Xunit;

/// <summary>用例执行器：用例体必须在调用线程之外执行，避免 UI 线程被同步数据库/解析工作阻塞。</summary>
public sealed class UseCaseRunnerTests
{
    [Fact]
    public async Task RunAsync_ExecutesBodyOffCallerContext_AndReturnsResult()
    {
        var previous = SynchronizationContext.Current;
        var context = new CountingSynchronizationContext();
        SynchronizationContext? bodyContext = context;
        var ran = false;
        var runner = new UseCaseRunner();

        // 在调用线程同步上下文生效期间发起用例；await 前恢复上下文，避免测试自身的续体投递干扰计数
        Task<Result<int>> pending;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            pending = runner.RunAsync(
                "offload-probe",
                ct =>
                {
                    ran = true;
                    bodyContext = SynchronizationContext.Current;
                    Assert.False(ct.IsCancellationRequested);
                    return Task.FromResult(Result<int>.Success(7));
                },
                CancellationToken.None);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        var result = await pending;
        Assert.True(ran);
        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value);
        Assert.Null(bodyContext);
        Assert.Equal(0, context.PostCount);
    }

    private sealed class CountingSynchronizationContext : SynchronizationContext
    {
        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            PostCount++;
            base.Post(d, state);
        }
    }
}
