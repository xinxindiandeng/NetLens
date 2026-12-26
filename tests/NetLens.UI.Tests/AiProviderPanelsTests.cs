namespace NetLens.UI.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Modules.Update;
using NetLens.Services.Ai;
using NetLens.Services.Diagnostics;
using NetLens.UI;
using Xunit;

/// <summary>AI Provider 面板视图模型自检：读取列表、编辑校验、保存、Key 只回状态、切换生效 / 关闭离线、测试连接成功与 AI-2001 降级。</summary>
public sealed class AiProviderPanelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AiProviderViewModel_LoadsSavesSelectsKeyAndTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), "netlens-ui-ai-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var state = new StubState();
            var service = new AiProviderSettingsService(
                Path.Combine(dir, "config", "ai-providers.json"),
                new InMemorySecretStore(),
                new RingBufferLogSink(64, LogLevel.Debug),
                SystemClock.Instance,
                engineFactory: (config, _) => new StubEngine(state, config.Model));
            var vm = new AiProviderViewModel(service);

            await vm.RefreshAsync(Ct);
            Assert.Equal(4, vm.Providers.Count);
            Assert.Equal("openai", vm.Selected!.Id);
            Assert.Contains("离线", vm.ActiveText, StringComparison.Ordinal);
            Assert.Contains("未启用", vm.StateText, StringComparison.Ordinal);

            vm.Select("deepseek");
            Assert.Equal("deepseek", vm.Selected!.Id);
            Assert.Equal("deepseek-chat", vm.ModelText);
            Assert.Contains("未设置", vm.ApiKeyHint, StringComparison.Ordinal);

            vm.BaseUrlText = "ftp://bad";
            await vm.SaveAsync(Ct);
            Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("http", vm.StatusText, StringComparison.OrdinalIgnoreCase);

            vm.BaseUrlText = "http://127.0.0.1:11434/v1";
            vm.ModelText = "deepseek-chat";
            await vm.SaveAsync(Ct);
            Assert.Contains("已保存", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal("http://127.0.0.1:11434/v1", vm.Selected!.BaseUrl);

            await vm.SetActiveAsync(Ct);
            Assert.Contains("deepseek", vm.ActiveText, StringComparison.Ordinal);
            Assert.Contains("已启用", vm.StateText, StringComparison.Ordinal);

            vm.ApiKeyText = "sk-ui-secret-123";
            await vm.SaveApiKeyAsync(Ct);
            Assert.Contains("已保存", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("已保存", vm.ApiKeyHint, StringComparison.Ordinal);
            Assert.Equal(string.Empty, vm.ApiKeyText);
            Assert.DoesNotContain("sk-ui-secret-123", await File.ReadAllTextAsync(service.SettingsPath, Ct), StringComparison.Ordinal);

            vm.TestPrompt = "测试问题";
            await vm.TestAsync(Ct);
            Assert.Contains("成功", vm.TestOutput, StringComparison.Ordinal);
            Assert.Contains("成功", vm.StatusText, StringComparison.Ordinal);

            state.Throw = true;
            await vm.TestAsync(Ct);
            Assert.Contains("失败", vm.TestOutput, StringComparison.Ordinal);
            Assert.Contains("AI-2001", vm.StatusText, StringComparison.Ordinal);

            await vm.ClearActiveAsync(Ct);
            Assert.Contains("未启用", vm.StateText, StringComparison.Ordinal);
            Assert.Contains("离线", vm.ActiveText, StringComparison.Ordinal);
            Assert.Contains("已关闭", vm.StatusText, StringComparison.Ordinal);

            vm.Select("nope");
            Assert.Contains("不在列表", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // 清理失败不影响测试结论。
            }
        }
    }

    [Fact]
    public async Task AiProviderViewModel_WithoutService_ReportsNotWired()
    {
        var vm = new AiProviderViewModel(null);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);

        await vm.RefreshAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.SaveAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.SetActiveAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.ClearActiveAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.SaveApiKeyAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.TestAsync(Ct);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);

        vm.Select("openai");
        Assert.Contains("不在列表", vm.StatusText, StringComparison.Ordinal);
    }

    private sealed class StubState
    {
        public bool Throw { get; set; }
    }

    private sealed class StubEngine(StubState state, string model) : IAiEngine
    {
        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (state.Throw)
            {
                throw new TimeoutException("stub timeout");
            }

            return Task.FromResult(new AiAnswer("回答：" + question.Prompt, FromAi: true, Model: model));
        }
    }
}
