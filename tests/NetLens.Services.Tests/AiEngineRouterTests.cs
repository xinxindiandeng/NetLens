namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Services.Ai;
using Xunit;

/// <summary>AI 路由器（M13 骨架）：未配置 / 成功 / 失败三条路径都如实标注来源与降级码。</summary>
public sealed class AiEngineRouterTests
{
    private static readonly AiQuestion Question = new("为什么这条流很慢？");

    [Fact]
    public async Task WithoutProvider_FallsBackToOfflineWithDegradedCode()
    {
        var router = new AiEngineRouter(provider: null);

        var answer = await router.AskAsync(Question, CancellationToken.None);

        Assert.False(answer.FromAi);
        Assert.Equal("AI-2001", answer.ErrorCode);
        Assert.Contains("未配置", answer.Text, StringComparison.Ordinal);
        Assert.False(router.HasProvider);
    }

    [Fact]
    public async Task ProviderAnswer_IsReturnedAsIs()
    {
        var router = new AiEngineRouter(new StubEngine(new AiAnswer("模型结论", FromAi: true, Model: "stub-1")));

        var answer = await router.AskAsync(Question, CancellationToken.None);

        Assert.True(answer.FromAi);
        Assert.Equal("模型结论", answer.Text);
        Assert.Null(answer.ErrorCode);
        Assert.True(router.HasProvider);
    }

    [Fact]
    public async Task ProviderFailure_DegradesToOfflineAndReportsReason()
    {
        var warnings = new List<string>();
        var router = new AiEngineRouter(new StubEngine(exception: new TimeoutException()), warn: warnings.Add);

        var answer = await router.AskAsync(Question, CancellationToken.None);

        Assert.False(answer.FromAi);
        Assert.Equal("AI-2001", answer.ErrorCode);
        Assert.Contains("TimeoutException", Assert.Single(warnings), StringComparison.Ordinal);
    }

    private sealed class StubEngine(AiAnswer? answer = null, Exception? exception = null) : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) =>
            exception is not null ? Task.FromException<AiAnswer>(exception) : Task.FromResult(answer!);
    }
}
