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

    [Fact]
    public async Task Registry_SelectsRegisteredProviderAndRejectsDuplicates()
    {
        var registry = new AiProviderRegistry();
        var engine = new StubEngine(new AiAnswer("注册表结论", FromAi: true, Model: "stub-1"));

        Assert.False(registry.Register(" ", engine));
        Assert.True(registry.Register("Stub", engine));
        Assert.False(registry.Register("stub", engine));
        Assert.Equal(["Stub"], registry.Names);
        Assert.Equal(1, registry.Count);
        Assert.True(registry.TryGet("STUB", out var resolved));
        Assert.Same(engine, resolved);

        var router = new AiEngineRouter(registry, "stub");
        Assert.True(router.HasProvider);
        Assert.Equal("注册表结论", (await router.AskAsync(Question, CancellationToken.None)).Text);

        var warnings = new List<string>();
        var missing = new AiEngineRouter(registry, "missing", warn: warnings.Add);
        Assert.False(missing.HasProvider);
        Assert.Contains("未登记", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.False((await missing.AskAsync(Question, CancellationToken.None)).FromAi);
    }

    [Theory]
    [InlineData("联系 alice@example.com", "联系 <email>")]
    [InlineData("手机 13812345678", "手机 <phone>")]
    [InlineData("身份证 11010519491231002X", "身份证 <id>")]
    [InlineData("来自 192.168.1.20", "来自 <ip>")]
    [InlineData("Bearer abcdefgh12345678", "Bearer <token>")]
    [InlineData("key sk-abcdefgh12345678", "key <token>")]
    [InlineData("Authorization: Bearer xyz", "Authorization: <secret>")]
    [InlineData("Cookie: sid=abc; uid=1", "Cookie: <secret>")]
    [InlineData(@"C:\Users\zhangsan\Documents\a.txt", @"C:\Users\<user>\Documents\a.txt")]
    [InlineData("卡号 6222021234567890123", "卡号 <card>")]
    [InlineData("这条流为什么重传？", "这条流为什么重传？")]
    public void Redactor_MasksCommonSensitiveFields(string input, string expected) =>
        Assert.Equal(expected, PromptRedactor.Redact(input));

    [Fact]
    public async Task RedactingEngine_SendsMaskedPromptToProvider()
    {
        AiQuestion? seen = null;
        var inner = new CapturingEngine(question => seen = question);

        var answer = await new RedactingAiEngine(inner).AskAsync(
            new AiQuestion("用户 alice@example.com 的 192.168.1.20 请求失败", ["flow-1"]),
            CancellationToken.None);

        Assert.True(answer.FromAi);
        Assert.NotNull(seen);
        Assert.Equal("用户 <email> 的 <ip> 请求失败", seen.Prompt);
        Assert.Equal(["flow-1"], seen.ContextRefs!);
    }

    private sealed class CapturingEngine(Action<AiQuestion> capture) : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            capture(question);
            return Task.FromResult(new AiAnswer("ok", FromAi: true));
        }
    }

    private sealed class StubEngine(AiAnswer? answer = null, Exception? exception = null) : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) =>
            exception is not null ? Task.FromException<AiAnswer>(exception) : Task.FromResult(answer!);
    }
}
