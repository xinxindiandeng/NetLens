namespace NetLens.Services.Tests;

using System.Text.Json;
using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Ai;
using NetLens.Modules.Storage;
using NetLens.Modules.Update;
using NetLens.Services.Ai;
using Xunit;

/// <summary>AI 服务门面（M13）：问答流式事件与对话历史、解释包、诊断流、过滤建议、工具确认与 Provider 测试。</summary>
public sealed class AiServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AskAsync_StreamsDeltaAndDone_AndRecordsConversation()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var engine = new StubEngine(new AiAnswer("模型回答", FromAi: true, Model: "stub-1"));
        var service = new AiService(new AssistantEngine(engine), clock: clock);

        var events = await CollectAsync(service.AskAsync(new AiPromptRequest("用户 alice@example.com 的问题", ContextRefs: ["packet:1"]), Ct));

        Assert.Equal(2, events.Count);
        Assert.Equal(AiStreamEventKind.Delta, events[0].Kind);
        Assert.Equal("模型回答", events[0].Text);
        Assert.Equal(AiStreamEventKind.Done, events[1].Kind);
        Assert.NotNull(engine.Last);
        Assert.Equal("用户 <email> 的问题", engine.Last!.Prompt);
        Assert.Equal(["packet:1"], engine.Last.ContextRefs ?? []);

        Assert.Equal(1, service.Conversations.Count);
        var conversations = await service.ListConversationsAsync(null, Ct);
        var conversation = Assert.Single(conversations);
        Assert.Equal("用户 <email> 的问题", conversation.Title);
        Assert.Equal(2, conversation.Messages.Count);
        Assert.Equal("user", conversation.Messages[0].Role);
        Assert.Equal("用户 <email> 的问题", conversation.Messages[0].Text);
        Assert.Equal("assistant", conversation.Messages[1].Role);
        Assert.Equal("模型回答", conversation.Messages[1].Text);
        Assert.Equal(clock.UtcNow, conversation.UpdatedAt);

        var continued = await CollectAsync(service.AskAsync(new AiPromptRequest("继续追问", ConversationId: conversation.Id), Ct));
        Assert.Equal(AiStreamEventKind.Done, continued[^1].Kind);
        Assert.Equal(1, service.Conversations.Count);
        var updated = await service.Conversations.GetAsync(conversation.Id, Ct);
        Assert.NotNull(updated);
        Assert.Equal("用户 <email> 的问题", updated!.Title);
        Assert.Equal(4, updated.Messages.Count);

        Assert.True(await service.DeleteConversationAsync(conversation.Id, Ct));
        Assert.False(await service.DeleteConversationAsync(conversation.Id, Ct));
        Assert.Empty(await service.ListConversationsAsync(null, Ct));
    }

    [Fact]
    public async Task AskAsync_EmptyPromptThrows_AndDegradedAnswerYieldsErrorEvent()
    {
        var offline = new StubEngine(new AiAnswer("离线回答", FromAi: false, ErrorCode: "AI-2001"));
        var service = new AiService(new AssistantEngine(offline));
        var empty = await Assert.ThrowsAsync<NetLensException>(() =>
            CollectAsync(service.AskAsync(new AiPromptRequest("   "), Ct)));
        Assert.Equal("ai.invalid_prompt", empty.Error.Code);
        Assert.Equal(ErrorKind.Validation, empty.Error.Kind);
        Assert.Null(offline.Last);

        var events = await CollectAsync(service.AskAsync(new AiPromptRequest("出了什么问题"), Ct));
        Assert.Equal(3, events.Count);
        Assert.Equal(AiStreamEventKind.Delta, events[0].Kind);
        Assert.Equal("离线回答", events[0].Text);
        Assert.Equal(AiStreamEventKind.Error, events[1].Kind);
        Assert.Equal("AI-2001", events[1].ErrorCode);
        Assert.Equal(AiStreamEventKind.Done, events[2].Kind);

        var plainOffline = new StubEngine(new AiAnswer("离线回答", FromAi: false));
        var plainService = new AiService(new AssistantEngine(plainOffline));
        var plainEvents = await CollectAsync(plainService.AskAsync(new AiPromptRequest("再问一次"), Ct));
        Assert.Equal(2, plainEvents.Count);
        Assert.Equal(AiStreamEventKind.Done, plainEvents[1].Kind);
    }

    [Fact]
    public async Task AskAsync_Timeout_CancelsSlowEngine()
    {
        var engine = new SlowEngine();
        var service = new AiService(new AssistantEngine(engine));
        var request = new AiPromptRequest("慢问题", Run: new AiRunOptions(Timeout: TimeSpan.FromMilliseconds(30)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CollectAsync(service.AskAsync(request, Ct)));
        Assert.True(engine.SawCancellation);
    }

    [Fact]
    public async Task ExplainPacketAsync_OfflineAndOnlinePaths_WithValidation()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        using var store = new InMemorySessionStore();
        await ModificationTestData.AddPacketAsync(store, clock, 5, [0x01, 0x02, 0x03], sessionId: null);
        var engine = new StubEngine(new AiAnswer("模型解释", FromAi: true, Model: "stub-1"));
        var assistant = new AssistantEngine(engine);
        var service = new AiService(assistant, sessions: store, clock: clock);

        var offline = await service.ExplainPacketAsync(5, new AiRunOptions(OfflineOnly: true), Ct);
        Assert.Equal(5, offline.PacketId);
        Assert.False(offline.Answer.FromAi);
        Assert.Contains("离线摘要：包 #5", offline.Summary, StringComparison.Ordinal);
        Assert.Contains("专家提示：无", offline.Summary, StringComparison.Ordinal);
        Assert.Empty(offline.Experts);
        Assert.Null(engine.Last);

        var online = await service.ExplainPacketAsync(5, null, Ct);
        Assert.Equal("模型解释", online.Summary);
        Assert.True(online.Answer.FromAi);
        Assert.NotNull(engine.Last);
        Assert.Contains("包 #5", engine.Last!.Prompt, StringComparison.Ordinal);
        Assert.Equal(["packet:5"], engine.Last.ContextRefs ?? []);

        var badPacket = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainPacketAsync(0, null, Ct));
        Assert.Equal("ai.invalid_packet", badPacket.Error.Code);
        Assert.Equal(ErrorKind.Validation, badPacket.Error.Kind);

        var missing = await Assert.ThrowsAsync<NetLensException>(() => service.ExplainPacketAsync(999, null, Ct));
        Assert.Equal("ai.packet_not_found", missing.Error.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);

        var noSessions = new AiService(assistant);
        var unsupported = await Assert.ThrowsAsync<NetLensException>(() => noSessions.ExplainPacketAsync(5, null, Ct));
        Assert.Equal("ai.sessions_unavailable", unsupported.Error.Code);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error.Kind);
    }

    [Fact]
    public async Task DiagnoseAsync_UsesFlowLookup_AndValidatesScope()
    {
        var start = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        var engine = new StubEngine(new AiAnswer("模型诊断", FromAi: true, Model: "stub-1"));
        var flow = new FlowSnapshot(
            7,
            new FlowKey(ProtocolId.Tcp, System.Net.IPAddress.Parse("10.0.0.1"), 50000, System.Net.IPAddress.Parse("10.0.0.2"), 80),
            FlowState.Established,
            ProtocolId.Http1,
            start,
            start.AddSeconds(1),
            100,
            1000,
            2000,
            new FlowMetrics(Retransmissions: 10, Resets: 1, RttMs: 400));
        var service = new AiService(
            new AssistantEngine(engine),
            flowLookup: id => id == 7 ? flow : null);

        var diagnosis = await service.DiagnoseAsync(new AiContextScope(AiScopeKind.Flow, FlowIds: [7]), null, Ct);
        Assert.True(diagnosis.FromAi);
        Assert.Equal("模型诊断", diagnosis.Answer.Text);
        Assert.True(diagnosis.Heuristic.HasFindings);
        Assert.Contains(diagnosis.Heuristic.Findings, finding => finding.Id == "tcp.retransmit");
        Assert.NotNull(engine.Last);
        Assert.Contains("流 7", engine.Last!.Prompt, StringComparison.Ordinal);

        var invalid = await Assert.ThrowsAsync<NetLensException>(() =>
            service.DiagnoseAsync(new AiContextScope(AiScopeKind.Session), null, Ct));
        Assert.Equal("ai.invalid_scope", invalid.Error.Code);
        Assert.Equal(ErrorKind.Validation, invalid.Error.Kind);

        var missing = await Assert.ThrowsAsync<NetLensException>(() =>
            service.DiagnoseAsync(new AiContextScope(AiScopeKind.Flow, FlowIds: [99]), null, Ct));
        Assert.Equal("ai.flow_not_found", missing.Error.Code);
        Assert.Equal(ErrorKind.NotFound, missing.Error.Kind);
    }

    [Fact]
    public async Task GenerateFilterAsync_DelegatesToAssistant()
    {
        var model = new StubEngine(new AiAnswer("```\nhttp.response.code >= 500\n```", FromAi: true, Model: "stub-1"));
        var service = new AiService(new AssistantEngine(model));
        var generated = await service.GenerateFilterAsync("看服务端错误", Ct);
        Assert.True(generated.FromAi);
        Assert.Equal("http.response.code >= 500", generated.Filter);

        var offline = new AiService(new AssistantEngine(new StubEngine(new AiAnswer("不知道", FromAi: false))));
        var fallback = await offline.GenerateFilterAsync("看看 5xx 响应", Ct);
        Assert.False(fallback.FromAi);
        Assert.Equal("http.response.code >= 500", fallback.Filter);
        Assert.Equal("AI-2001", fallback.ErrorCode);

        var empty = await Assert.ThrowsAsync<NetLensException>(() => offline.GenerateFilterAsync("   ", Ct));
        Assert.Equal("ai.invalid_prompt", empty.Error.Code);
    }

    [Fact]
    public async Task AiAssistUseCase_ExplainsPacketAndSuggestsFilter()
    {
        using var store = new InMemorySessionStore();
        await ModificationTestData.AddPacketAsync(store, new FakeClock(DateTimeOffset.UnixEpoch), 6, [0x01]);
        var service = new AiService(new AssistantEngine(OfflineAiEngine.Instance), sessions: store);
        var log = new CollectingLogSink();
        var useCase = new AiAssistUseCase(service, new UseCaseRunner(log, new FakeClock(DateTimeOffset.UnixEpoch)));

        var explained = await useCase.ExplainPacketAsync(new AiExplainPacketCommand(6, OfflineOnly: true), Ct);
        Assert.True(explained.IsSuccess);
        Assert.Equal(6, explained.Value!.PacketId);
        Assert.True(log.HasEvent(LogEvents.UseCaseCompleted));

        var missing = await useCase.ExplainPacketAsync(new AiExplainPacketCommand(999), Ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);

        var suggest = await useCase.SuggestFilterAsync("看看 5xx 响应", Ct);
        Assert.True(suggest.IsSuccess);
        Assert.Equal("http.response.code >= 500", suggest.Value!.Filter);
    }

    [Fact]
    public async Task InvokeToolAsync_ReadOnlyMutatingConfirmationAndErrors()
    {
        var registry = new AiToolRegistry();
        var echo = new RecordingTool("echo", mutating: false);
        var writer = new RecordingTool("apply_rule", mutating: true);
        var failing = new RecordingTool("fail", mutating: false, _ => throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "tool.failed", "boom")));
        var badJson = new RecordingTool("bad_json", mutating: false, _ => throw new JsonException("非法入参"));
        Assert.True(registry.Register(echo));
        Assert.True(registry.Register(writer));
        Assert.True(registry.Register(failing));
        Assert.True(registry.Register(badJson));
        var service = new AiService(new AssistantEngine(OfflineAiEngine.Instance), tools: registry);
        var args = JsonSerializer.SerializeToElement(new { value = 42 });

        var readOnly = await service.InvokeToolAsync("ECHO", args, confirm: null, Ct);
        Assert.True(readOnly.IsSuccess);
        Assert.Equal("echo", readOnly.ToolName);
        Assert.NotNull(readOnly.OutputJson);
        Assert.Contains("\"ok\":true", readOnly.OutputJson, StringComparison.Ordinal);
        Assert.Equal(1, echo.Calls);

        var noConfirm = await service.InvokeToolAsync("apply_rule", args, confirm: null, Ct);
        Assert.False(noConfirm.IsSuccess);
        Assert.Equal("ai.tool_declined", noConfirm.ErrorCode);
        Assert.Equal("写操作工具需要用户确认。", noConfirm.Error);
        Assert.Equal(0, writer.Calls);

        MutatingToolRequest? captured = null;
        var rejected = await service.InvokeToolAsync(
            "apply_rule",
            args,
            confirm: request =>
            {
                captured = request;
                return Task.FromResult(false);
            },
            Ct);
        Assert.False(rejected.IsSuccess);
        Assert.Equal("ai.tool_declined", rejected.ErrorCode);
        Assert.Equal("用户未确认，已取消工具调用。", rejected.Error);
        Assert.Equal(0, writer.Calls);
        Assert.NotNull(captured);
        Assert.Equal("apply_rule", captured!.ToolName);
        Assert.True(captured.RequiresConfirmation);

        var approved = await service.InvokeToolAsync("apply_rule", args, confirm: _ => Task.FromResult(true), Ct);
        Assert.True(approved.IsSuccess);
        Assert.Equal(1, writer.Calls);
        Assert.Contains("\"ok\":true", approved.OutputJson!, StringComparison.Ordinal);

        var failed = await service.InvokeToolAsync("fail", args, null, Ct);
        Assert.False(failed.IsSuccess);
        Assert.Equal("tool.failed", failed.ErrorCode);
        Assert.Equal("boom", failed.Error);

        var invalid = await service.InvokeToolAsync("bad_json", args, null, Ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("ai.tool_invalid_arguments", invalid.ErrorCode);
        Assert.Equal("非法入参", invalid.Error);

        var unknown = await Assert.ThrowsAsync<NetLensException>(() => service.InvokeToolAsync("nope", args, null, Ct));
        Assert.Equal("ai.tool_not_found", unknown.Error.Code);
        Assert.Equal(ErrorKind.Validation, unknown.Error.Kind);

        var blank = await Assert.ThrowsAsync<NetLensException>(() => service.InvokeToolAsync("  ", args, null, Ct));
        Assert.Equal("ai.tool_not_found", blank.Error.Code);

        var withoutTools = new AiService(new AssistantEngine(OfflineAiEngine.Instance));
        var noRegistry = await Assert.ThrowsAsync<NetLensException>(() => withoutTools.InvokeToolAsync("echo", args, null, Ct));
        Assert.Equal("ai.tool_not_found", noRegistry.Error.Code);
    }

    [Fact]
    public async Task TestProviderAsync_Cases()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var withoutProviders = new AiService(new AssistantEngine(OfflineAiEngine.Instance));

        var unavailable = await Assert.ThrowsAsync<NetLensException>(() => withoutProviders.TestProviderAsync("openai", Ct));
        Assert.Equal("ai.providers_unavailable", unavailable.Error.Code);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error.Kind);

        var path = TempSettingsPath();
        try
        {
            var engine = new StubEngine(new AiAnswer("OK", FromAi: true, Model: "stub-1"));
            using var settings = new AiProviderSettingsService(
                path,
                new InMemorySecretStore(),
                new CollectingLogSink(),
                clock,
                engineFactory: (_, _) => engine);
            var service = new AiService(new AssistantEngine(OfflineAiEngine.Instance), providers: settings);

            var emptyId = await Assert.ThrowsAsync<NetLensException>(() => service.TestProviderAsync("  ", Ct));
            Assert.Equal("ai.unknown_provider", emptyId.Error.Code);
            Assert.Equal(ErrorKind.Validation, emptyId.Error.Kind);

            var unknown = await service.TestProviderAsync("nope", Ct);
            Assert.False(unknown.Ok);
            Assert.Equal("ai.unknown_provider", unknown.ErrorCode);

            var ok = await service.TestProviderAsync(" openai ", Ct);
            Assert.True(ok.Ok);
            Assert.Equal("OK", ok.Message);
            Assert.Equal("stub-1", ok.Model);
            Assert.Null(ok.ErrorCode);
            Assert.NotNull(engine.Last);
            Assert.Equal("请回复 OK，用于测试连接。", engine.Last!.Prompt);
        }
        finally
        {
            TryDeleteDirectory(Path.GetDirectoryName(path)!);
        }
    }

    [Fact]
    public void RedactionPipeline_MasksSensitiveValues()
    {
        Assert.Equal(string.Empty, RedactionPipeline.Redact(null));
        Assert.Equal(string.Empty, RedactionPipeline.Redact(string.Empty));

        var redacted = RedactionPipeline.Redact("Authorization: Bearer abcdefgh12345\n联系人 alice@example.com 使用 sk-1234567890");
        Assert.DoesNotContain("abcdefgh12345", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("alice@example.com", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-1234567890", redacted, StringComparison.Ordinal);
        Assert.Contains("<secret>", redacted, StringComparison.Ordinal);
        Assert.Contains("<email>", redacted, StringComparison.Ordinal);
        Assert.Contains("<token>", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConversationStore_EnforcesCapacity_AndFiltersBySession()
    {
        var store = new AiConversationStore(maxConversations: 2);
        Assert.Equal(2, store.MaxConversations);
        var start = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        var first = new AiConversation(Guid.NewGuid(), 1, "第一", [], start);
        var second = new AiConversation(Guid.NewGuid(), 2, "第二", [], start.AddSeconds(1));
        var third = new AiConversation(Guid.NewGuid(), 1, "第三", [], start.AddSeconds(2));

        await store.SaveAsync(first, Ct);
        await store.SaveAsync(second, Ct);
        Assert.Equal(2, store.Count);
        await store.SaveAsync(third, Ct);
        Assert.Equal(2, store.Count);
        Assert.Null(await store.GetAsync(first.Id, Ct));

        var sessionOne = await store.ListAsync(sessionId: 1, Ct);
        Assert.Equal("第三", Assert.Single(sessionOne).Title);
        var all = await store.ListAsync(null, Ct);
        Assert.Equal(2, all.Count);
        Assert.Equal("第二", all[0].Title);
        Assert.Equal("第三", all[1].Title);

        await store.SaveAsync(second with { Title = "第二版", UpdatedAt = start.AddSeconds(5) }, Ct);
        Assert.Equal(2, store.Count);
        var refreshed = await store.GetAsync(second.Id, Ct);
        Assert.Equal("第二版", refreshed!.Title);
        var ordered = await store.ListAsync(null, Ct);
        Assert.Equal("第三", ordered[0].Title);
        Assert.Equal("第二版", ordered[1].Title);

        Assert.True(await store.DeleteAsync(third.Id, Ct));
        Assert.False(await store.DeleteAsync(third.Id, Ct));
        Assert.Equal(1, store.Count);
    }

    private static async Task<List<T>> CollectAsync<T>(IAsyncEnumerable<T> source)
    {
        var items = new List<T>();
        await foreach (var item in source.ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    private static string TempSettingsPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "netlens-ai-service-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "ai-providers.json");
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败。
        }
    }

    private sealed class StubEngine(AiAnswer answer) : IAiEngine
    {
        public AiQuestion? Last { get; private set; }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Last = question;
            return Task.FromResult(answer);
        }
    }

    private sealed class SlowEngine : IAiEngine
    {
        public bool SawCancellation { get; private set; }

        public async Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                SawCancellation = true;
                throw;
            }

            return new AiAnswer("不应到达", FromAi: true);
        }
    }

    private sealed class RecordingTool(string name, bool mutating, Func<JsonElement, JsonElement>? handler = null) : IAiTool
    {
        private int _calls;

        public string Name => name;

        public string Description => "测试工具";

        public bool IsMutating => mutating;

        public int Calls => Volatile.Read(ref _calls);

        public ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            ct.ThrowIfCancellationRequested();
            var value = handler is null ? JsonSerializer.SerializeToElement(new { ok = true }) : handler(arguments);
            return ValueTask.FromResult(value);
        }
    }
}
