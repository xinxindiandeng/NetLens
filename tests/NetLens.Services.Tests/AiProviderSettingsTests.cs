namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Modules.Ai;
using NetLens.Modules.Update;
using NetLens.Services.Ai;
using Xunit;

/// <summary>AI Provider 设置服务与 M13 模块：配置校验与持久化、Key 只进凭据存储、AI-2001 降级、OpenAI 兼容 Provider 与工具注册表。</summary>
public sealed class AiProviderSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settings_SaveLoadAndValidate_Work()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "config", "ai-providers.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var service = CreateService(path, clock, new StubState());

        var loaded = await service.LoadAsync(Ct);
        Assert.Null(loaded.ActiveProviderId);
        Assert.Equal(4, loaded.Providers.Count);
        Assert.Contains(loaded.Providers, item => item.Id == "openai" && item.BaseUrl == "https://api.openai.com/v1");

        var badUrl = await Assert.ThrowsAsync<NetLensException>(() => service.SaveProviderAsync(new AiProviderConfig("openai", "ftp://x", "m"), Ct));
        Assert.Equal("ai.invalid_base_url", badUrl.Code);
        var unknown = await Assert.ThrowsAsync<NetLensException>(() => service.SaveProviderAsync(new AiProviderConfig("nope", "http://127.0.0.1:1/v1", "m"), Ct));
        Assert.Equal("ai.unknown_provider", unknown.Code);
        var badModel = await Assert.ThrowsAsync<NetLensException>(() => service.SaveProviderAsync(new AiProviderConfig("openai", "http://127.0.0.1:1/v1", "  "), Ct));
        Assert.Equal("ai.invalid_model", badModel.Code);

        var saved = await service.SaveProviderAsync(new AiProviderConfig("openai", "http://127.0.0.1:1234/v1/", "my-model"), Ct);
        Assert.Contains(saved.Providers, item => item.Id == "openai" && item.BaseUrl == "http://127.0.0.1:1234/v1" && item.Model == "my-model");
        await service.SetActiveAsync("deepseek", Ct);
        Assert.Equal("deepseek", service.Current.ActiveProviderId);

        var badActive = await Assert.ThrowsAsync<NetLensException>(() => service.SetActiveAsync("nope", Ct));
        Assert.Equal("ai.unknown_provider", badActive.Code);

        var reloadedService = CreateService(path, clock, new StubState());
        var reloaded = await reloadedService.LoadAsync(Ct);
        Assert.Equal("deepseek", reloaded.ActiveProviderId);
        Assert.Contains(reloaded.Providers, item => item.Id == "openai" && item.BaseUrl == "http://127.0.0.1:1234/v1" && item.Model == "my-model");

        var summaries = await service.GetSummariesAsync(Ct);
        Assert.True(summaries.Single(item => item.Id == "deepseek").IsActive);
        Assert.False(summaries.Single(item => item.Id == "openai").IsActive);

        await File.WriteAllTextAsync(path, "{not json", Ct);
        var fallbackService = CreateService(path, clock, new StubState());
        var fallback = await fallbackService.LoadAsync(Ct);
        Assert.Null(fallback.ActiveProviderId);
        Assert.Equal(4, fallback.Providers.Count);
    }

    [Fact]
    public async Task ApiKey_IsStoredOnlyInSecretStore_NotInSettingsFile()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "ai-providers.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var service = CreateService(path, clock, new StubState());
        await service.LoadAsync(Ct);
        await service.SetActiveAsync("openai", Ct);

        await service.SetApiKeyAsync("openai", "sk-secret-1234567890", Ct);
        Assert.True(await service.HasApiKeyAsync("openai", Ct));
        var summaries = await service.GetSummariesAsync(Ct);
        Assert.True(summaries.Single(item => item.Id == "openai").HasApiKey);
        Assert.False(summaries.Single(item => item.Id == "deepseek").HasApiKey);
        Assert.True(service.Registry.TryGet("openai", out _));

        var json = await File.ReadAllTextAsync(path, Ct);
        Assert.DoesNotContain("sk-secret-1234567890", json, StringComparison.Ordinal);
        Assert.DoesNotContain("apiKey", json, StringComparison.OrdinalIgnoreCase);

        await service.SetApiKeyAsync("openai", "   ", Ct);
        Assert.False(await service.HasApiKeyAsync("openai", Ct));

        var unknown = await Assert.ThrowsAsync<NetLensException>(() => service.SetApiKeyAsync("nope", "x", Ct));
        Assert.Equal("ai.unknown_provider", unknown.Code);
        var tooLong = await Assert.ThrowsAsync<NetLensException>(() => service.SetApiKeyAsync("openai", new string('k', 5000), Ct));
        Assert.Equal("ai.invalid_api_key", tooLong.Code);
    }

    [Fact]
    public async Task AskAndTest_DegradeToOfflineWithAi2001_AndSucceedWhenProviderAnswers()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "ai-providers.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var state = new StubState { Throw = true };
        var service = CreateService(path, clock, state, log);
        await service.LoadAsync(Ct);

        // 未配置 Provider：直接离线回退并记 AI-2001。
        var offline = await service.AskAsync("你好", Ct);
        Assert.False(offline.FromAi);
        Assert.Equal(LogEvents.AiProviderDegraded, offline.ErrorCode);
        Assert.True(log.HasEvent(LogEvents.AiProviderDegraded));

        // Provider 抛错：路由器降级离线并记 AI-2001。
        await service.SetActiveAsync("openai", Ct);
        var failed = await service.AskAsync("你好", Ct);
        Assert.False(failed.FromAi);
        Assert.Equal(LogEvents.AiProviderDegraded, failed.ErrorCode);
        var failedTest = await service.TestAsync("openai", "测试", Ct);
        Assert.False(failedTest.Ok);
        Assert.Equal(LogEvents.AiProviderDegraded, failedTest.ErrorCode);

        // Provider 正常回答：原样返回。
        state.Throw = false;
        var ok = await service.AskAsync("你好", Ct);
        Assert.True(ok.FromAi);
        Assert.Equal("gpt-4o-mini", ok.Model);
        var okTest = await service.TestAsync("openai", "测试", Ct);
        Assert.True(okTest.Ok);
        Assert.Equal("gpt-4o-mini", okTest.Model);
        Assert.Null(okTest.ErrorCode);

        var unknownTest = await service.TestAsync("nope", "测试", Ct);
        Assert.False(unknownTest.Ok);
        Assert.Equal("ai.unknown_provider", unknownTest.ErrorCode);
    }

    [Fact]
    public async Task Module_ProviderCatalogAndOpenAiCompatibleProvider_HandleSuccessAndErrors()
    {
        var module = new AiModule();
        Assert.Equal("ai", module.Descriptor.Id);
        Assert.False(module.Descriptor.Required);
        Assert.Equal(ModuleLoadTrigger.OnFeatureUse, module.Descriptor.LoadTrigger);
        await module.InitializeAsync(null!, Ct);
        await module.StartAsync(Ct);
        await module.StopAsync(Ct);

        Assert.Equal(4, AiProviderCatalog.All.Count);
        Assert.True(AiProviderCatalog.TryGet("OPENAI", out var openai));
        Assert.Equal("openai", openai.Id);
        Assert.False(AiProviderCatalog.TryGet("nope", out _));

        var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, "{\"model\":\"resp-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"你好\"}}],\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":7}}"));
        using var client = new HttpClient(handler);
        var provider = new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "test-model", "sk-test", client);
        var answer = await provider.AskAsync(new AiQuestion("解释这个流", MaxTokens: 128), Ct);
        Assert.True(answer.FromAi);
        Assert.Equal("你好", answer.Text);
        Assert.Equal("resp-model", answer.Model);
        Assert.Equal(12, answer.PromptTokens);
        Assert.Equal(7, answer.CompletionTokens);
        Assert.Equal("http://127.0.0.1:9999/v1/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer sk-test", handler.LastAuthorization);
        Assert.Contains("\"model\":\"test-model\"", handler.LastBody, StringComparison.Ordinal);
        Assert.Contains("\"max_tokens\":128", handler.LastBody, StringComparison.Ordinal);
        Assert.Contains("解释这个流", handler.LastBody, StringComparison.Ordinal);

        var withFullEndpoint = new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1/chat/completions", "m", httpClient: client);
        Assert.Equal("http://127.0.0.1:9999/v1/chat/completions", withFullEndpoint.Endpoint);

        var errorHandler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.InternalServerError, "boom"));
        using var errorClient = new HttpClient(errorHandler);
        var errorProvider = new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "test-model", httpClient: errorClient);
        var error = await errorProvider.AskAsync(new AiQuestion("hi"), Ct);
        Assert.False(error.FromAi);
        Assert.Equal(LogEvents.AiProviderDegraded, error.ErrorCode);
        Assert.Contains("500", error.Text, StringComparison.Ordinal);

        var badJsonHandler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, "not json"));
        using var badJsonClient = new HttpClient(badJsonHandler);
        var badJson = await new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "m", httpClient: badJsonClient).AskAsync(new AiQuestion("hi"), Ct);
        Assert.False(badJson.FromAi);
        Assert.Equal(LogEvents.AiProviderDegraded, badJson.ErrorCode);

        var emptyHandler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, "{}"));
        using var emptyClient = new HttpClient(emptyHandler);
        var empty = await new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "m", httpClient: emptyClient).AskAsync(new AiQuestion("hi"), Ct);
        Assert.False(empty.FromAi);
        Assert.Equal(LogEvents.AiProviderDegraded, empty.ErrorCode);
    }

    [Fact]
    public async Task ToolRegistry_RegistersInvokesAndRejectsUnknown()
    {
        var registry = new AiToolRegistry();
        var tool = new EchoTool("ping");
        Assert.True(registry.Register(tool));
        Assert.False(registry.Register(new EchoTool("PING")));
        Assert.False(registry.Register(new EchoTool("  ")));
        Assert.Equal(1, registry.Count);
        Assert.Single(registry.Tools);
        Assert.True(registry.TryGet("PING", out var found));
        Assert.Same(tool, found);

        using var args = JsonDocument.Parse("{\"x\":1}");
        var result = await registry.InvokeAsync("ping", args.RootElement, Ct);
        Assert.True(result.GetProperty("ok").GetBoolean());

        var missing = await Assert.ThrowsAsync<NetLensException>(() => registry.InvokeAsync("nope", args.RootElement, Ct).AsTask());
        Assert.Equal("ai.tool_not_found", missing.Code);
    }

    private static AiProviderSettingsService CreateService(
        string path,
        IClock clock,
        StubState state,
        CollectingLogSink? log = null) =>
        new(
            path,
            new InMemorySecretStore(),
            log ?? new CollectingLogSink(),
            clock,
            engineFactory: (config, _) => new StubEngine(state, config.Model));

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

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

    [Fact]
    public async Task OpenAiCompatibleProvider_StreamingParsesSseDeltas()
    {
        var sse = "data: {\"model\":\"m-stream\",\"choices\":[{\"delta\":{\"content\":\"{\\\"insights\\\"\"}}]}\n\n"
            + "data: {\"choices\":[{\"delta\":{\"content\":\":[]}\"}}]}\n\n"
            + "data: [DONE]\n\n";
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sse) });
        using var client = new HttpClient(handler);
        var provider = new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "test-model", "sk-test", client);

        var chunks = new List<AiAnswerChunk>();
        await foreach (var chunk in provider.AskStreamingAsync(new AiQuestion("综合"), Ct))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("{\"insights\":[]}", string.Concat(chunks.Select(chunk => chunk.Text)));
        Assert.True(chunks[^1].IsFinal);
        Assert.Equal("m-stream", chunks[0].Model);
        Assert.Null(chunks[^1].ErrorCode);
        Assert.Contains("\"stream\":true", handler.LastBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiCompatibleProvider_StreamingFailure_DegradesWithCode()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("boom") });
        using var client = new HttpClient(handler);
        var provider = new OpenAiCompatibleProvider("openai", "http://127.0.0.1:9999/v1", "test-model", httpClient: client);

        var chunks = new List<AiAnswerChunk>();
        await foreach (var chunk in provider.AskStreamingAsync(new AiQuestion("x"), Ct))
        {
            chunks.Add(chunk);
        }

        var only = Assert.Single(chunks);
        Assert.True(only.IsFinal);
        Assert.NotNull(only.ErrorCode);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastAuthorization { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastAuthorization = request.Headers.Authorization?.ToString();
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return responder(request);
        }
    }

    private sealed class EchoTool(string name) : IAiTool
    {
        public string Name => name;

        public string Description => "回显测试工具";

        public ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
        {
            using var document = JsonDocument.Parse("{\"ok\":true}");
            return ValueTask.FromResult(document.RootElement.Clone());
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-ai-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
                // 清理失败不影响测试结论。
            }
        }
    }
}
