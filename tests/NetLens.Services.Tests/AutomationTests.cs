namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Modules.Automation;
using NetLens.Services.Automation;
using Xunit;

/// <summary>M21 自动化：接管域互斥、WebHook 配额 / 非法载荷 / 失败计数、转发器队满丢弃与熔断、规则存储与配置持久化。</summary>
public sealed class AutomationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Gate_EnforcesSingleOwner_AndReleaseReturnsToBuiltInRules()
    {
        var gate = new AutomationGate();
        Assert.Equal(AutomationDomain.BuiltInRules, gate.Owner);

        Assert.True(gate.Acquire(AutomationDomain.WebHook, out var error));
        Assert.Null(error);
        Assert.Equal(AutomationDomain.WebHook, gate.Owner);

        Assert.False(gate.Acquire(AutomationDomain.Forwarder, out var conflict));
        Assert.Contains("WebHook", conflict, StringComparison.Ordinal);
        Assert.Equal(AutomationDomain.WebHook, gate.Owner);

        Assert.False(gate.Release(AutomationDomain.Forwarder));
        Assert.True(gate.Release(AutomationDomain.WebHook));
        Assert.Equal(AutomationDomain.BuiltInRules, gate.Owner);

        Assert.True(gate.Acquire(AutomationDomain.Forwarder, out _));
        Assert.True(gate.Release(AutomationDomain.Forwarder));
        Assert.Equal(AutomationDomain.BuiltInRules, gate.Owner);
    }

    [Fact]
    public async Task WebHook_Notify_CountsSuccessFailureDropsAndLogsCodes()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        var budget = new AutomationBudget(maxPerSecond: 2, clock: clock);
        var fail = false;
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(fail ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)));
        using var dispatcher = new WebHookDispatcher(clock, log, gate, budget, http, TimeSpan.FromSeconds(1));

        var badUrl = await Assert.ThrowsAsync<NetLensException>(() => dispatcher.StartAsync("ftp://example.com/hook", Ct));
        Assert.Equal("automation.invalid_url", badUrl.Code);

        await dispatcher.StartAsync("https://example.com/hook", Ct);
        Assert.True(dispatcher.IsRunning);
        Assert.Equal(AutomationDomain.WebHook, gate.Owner);
        Assert.True(log.HasEvent(LogEvents.WebHookStateChanged));

        var again = await Assert.ThrowsAsync<NetLensException>(() => dispatcher.StartAsync("https://example.com/hook", Ct));
        Assert.Equal("automation.already_running", again.Code);

        var ok = await dispatcher.NotifyAsync("{\"a\":1}", Ct);
        Assert.True(ok.Ok);
        Assert.Equal(200, ok.StatusCode);

        var invalid = await dispatcher.NotifyAsync("not-json", Ct);
        Assert.False(invalid.Ok);
        Assert.True(log.HasEvent(LogEvents.WebHookProtocolInvalid));

        fail = true;
        var failed = await dispatcher.NotifyAsync("{\"a\":2}", Ct);
        Assert.False(failed.Ok);
        Assert.Equal(500, failed.StatusCode);
        Assert.True(log.HasEvent(LogEvents.WebHookTargetFailed));

        // 同一秒内第 3 条超出每秒配额（maxPerSecond = 2），丢弃并记 HOK-2002。
        var overBudget = await dispatcher.NotifyAsync("{\"a\":3}", Ct);
        Assert.False(overBudget.Ok);
        Assert.True(log.HasEvent(LogEvents.WebHookBudgetExceeded));

        var stats = dispatcher.Stats;
        Assert.Equal(1, stats.Success);
        Assert.Equal(1, stats.Failure);
        Assert.Equal(2, stats.Dropped);

        clock.Advance(TimeSpan.FromSeconds(1));
        fail = false;
        var afterWindow = await dispatcher.NotifyAsync("{\"a\":4}", Ct);
        Assert.True(afterWindow.Ok);

        await dispatcher.StopAsync(Ct);
        Assert.False(dispatcher.IsRunning);
        Assert.Equal(AutomationDomain.BuiltInRules, gate.Owner);

        var stopped = await dispatcher.NotifyAsync("{\"a\":5}", Ct);
        Assert.False(stopped.Ok);
        Assert.Contains("未启动", stopped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebHook_Decide_ParsesAllowDenyAndFallsBack()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        var budget = new AutomationBudget(maxPerSecond: 10, clock: clock);
        var body = "{\"decision\":\"deny\",\"reason\":\"规则 3 拒绝\"}";
        var status = HttpStatusCode.OK;
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));
        using var dispatcher = new WebHookDispatcher(clock, log, gate, budget, http, TimeSpan.FromSeconds(1));

        var notRunning = await dispatcher.DecideAsync("{\"packet\":1}", Ct);
        Assert.Equal(AutomationDecisionKind.Fallback, notRunning.Kind);

        await dispatcher.StartAsync("https://example.com/hook", Ct);

        var denied = await dispatcher.DecideAsync("{\"packet\":1}", Ct);
        Assert.True(denied.Kind == AutomationDecisionKind.Deny, $"期望 Deny，实际 {denied.Kind}：{denied.Reason}（HTTP {denied.StatusCode}）");
        Assert.Contains("拒绝", denied.Reason, StringComparison.Ordinal);

        body = "{\"decision\":\"Allow\"}";
        var allowed = await dispatcher.DecideAsync("{\"packet\":2}", Ct);
        Assert.Equal(AutomationDecisionKind.Allow, allowed.Kind);

        // 响应里没有可识别的 decision → 回落内置规则并记 RUL-2006。
        body = "{\"verdict\":\"maybe\"}";
        var unknown = await dispatcher.DecideAsync("{\"packet\":3}", Ct);
        Assert.Equal(AutomationDecisionKind.Fallback, unknown.Kind);
        Assert.True(log.HasEvent(LogEvents.RuleWebHookFallback));

        status = HttpStatusCode.InternalServerError;
        var failed = await dispatcher.DecideAsync("{\"packet\":4}", Ct);
        Assert.Equal(AutomationDecisionKind.Fallback, failed.Kind);
        Assert.Equal(500, failed.StatusCode);

        Assert.Equal(3, dispatcher.Stats.Success);
        Assert.Equal(1, dispatcher.Stats.Failure);
    }

    [Fact]
    public async Task AutomationService_DecideWebHook_PassesThroughAndFallsBack()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        var body = "{\"decision\":\"deny\",\"reason\":\"服务层拒绝\"}";
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));
        using var webHook = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http, TimeSpan.FromSeconds(1));
        var forwarder = new ForwarderDispatcher(clock, log, gate, http);
        var service = new AutomationService(gate, webHook, forwarder, new InMemoryAutomationRuleStore(), log);

        // 未启动：服务层透传也回落内置规则。
        var notRunning = await service.DecideWebHookAsync("{\"event\":\"netlens.webhook.decision\"}", Ct);
        Assert.Equal(AutomationDecisionKind.Fallback, notRunning.Kind);

        await service.StartWebHookAsync("https://example.com/hook", Ct);
        var denied = await service.DecideWebHookAsync("{\"event\":\"netlens.webhook.decision\"}", Ct);
        Assert.Equal(AutomationDecisionKind.Deny, denied.Kind);
        Assert.Contains("服务层拒绝", denied.Reason, StringComparison.Ordinal);

        body = "{\"decision\":\"allow\"}";
        var allowed = await service.DecideWebHookAsync("{\"event\":\"netlens.webhook.decision\"}", Ct);
        Assert.Equal(AutomationDecisionKind.Allow, allowed.Kind);
        await service.StopWebHookAsync(Ct);
    }

    [Fact]
    public async Task WebHook_StartConflict_WithForwarder_IsRejected()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        using var webHook = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http);
        var forwarder = new ForwarderDispatcher(clock, log, gate, http);

        await forwarder.StartAsync("https://example.com/forward", 2, 100, Ct);
        Assert.Equal(AutomationDomain.Forwarder, gate.Owner);

        var conflict = await Assert.ThrowsAsync<NetLensException>(() => webHook.StartAsync("https://example.com/hook", Ct));
        Assert.Equal("automation.domain_conflict", conflict.Code);
        Assert.Contains("转发器", conflict.Error.Message, StringComparison.Ordinal);

        await forwarder.StopAsync(Ct);
        await webHook.StartAsync("https://example.com/hook", Ct);
        Assert.True(webHook.IsRunning);
        await webHook.StopAsync(Ct);
    }

    [Fact]
    public async Task Forwarder_EnqueueValidation_QueueFullDrops_AndCircuitBreaks()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        var fail = true;
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(fail ? HttpStatusCode.BadGateway : HttpStatusCode.OK)));
        var dispatcher = new ForwarderDispatcher(clock, log, gate, http, TimeSpan.FromSeconds(1));

        var badConcurrency = await Assert.ThrowsAsync<NetLensException>(() => dispatcher.StartAsync("https://example.com/fwd", 0, 100, Ct));
        Assert.Equal("automation.invalid_concurrency", badConcurrency.Code);
        var badQueue = await Assert.ThrowsAsync<NetLensException>(() => dispatcher.StartAsync("https://example.com/fwd", 2, 100001, Ct));
        Assert.Equal("automation.invalid_queue_capacity", badQueue.Code);

        // 未启动时入队丢弃。
        Assert.False(dispatcher.Enqueue("{\"a\":1}"));
        Assert.Equal(1, dispatcher.Stats.Dropped);

        await dispatcher.StartAsync("https://example.com/fwd", concurrency: 1, queueCapacity: 2, Ct);
        Assert.True(dispatcher.IsRunning);
        Assert.Equal(AutomationDomain.Forwarder, gate.Owner);
        Assert.True(log.HasEvent(LogEvents.ForwarderStateChanged));

        Assert.False(dispatcher.Enqueue("not-json"));
        Assert.True(dispatcher.Enqueue("{\"a\":1}"));
        Assert.True(dispatcher.Enqueue("{\"a\":2}"));
        Assert.False(dispatcher.Enqueue("{\"a\":3}"));
        Assert.True(log.HasEvent(LogEvents.ForwarderQueueDropped));
        Assert.Equal(2, dispatcher.Stats.Queued);
        Assert.Equal(2, dispatcher.Stats.Dropped);

        // 队列中 2 条目标连续失败 2 次；再入队 1 条失败触发第 3 次 → 熔断 30 秒。
        await dispatcher.FlushAsync(Ct);
        Assert.Equal(0, dispatcher.Stats.Queued);
        Assert.Equal(2, dispatcher.Stats.Failed);
        Assert.False(dispatcher.Stats.CircuitOpen);
        Assert.True(dispatcher.Enqueue("{\"a\":4}"));
        await dispatcher.FlushAsync(Ct);
        Assert.Equal(3, dispatcher.Stats.Failed);
        Assert.True(dispatcher.Stats.CircuitOpen);
        Assert.True(log.HasEvent(LogEvents.ForwarderCircuitOpen));
        Assert.True(log.HasEvent(LogEvents.ForwarderTargetFailed));

        // 熔断期间入队丢弃。
        var droppedBefore = dispatcher.Stats.Dropped;
        Assert.False(dispatcher.Enqueue("{\"a\":5}"));
        Assert.Equal(droppedBefore + 1, dispatcher.Stats.Dropped);

        // 冷却 30 秒后恢复，目标成功则计数。
        clock.Advance(TimeSpan.FromSeconds(31));
        fail = false;
        Assert.False(dispatcher.Stats.CircuitOpen);
        Assert.True(dispatcher.Enqueue("{\"a\":6}"));
        await dispatcher.FlushAsync(Ct);
        Assert.Equal(1, dispatcher.Stats.Sent);
        Assert.Equal(0, dispatcher.Stats.Queued);

        var testOk = await dispatcher.TestAsync("https://example.com/fwd", Ct);
        Assert.True(testOk.Ok);

        await dispatcher.StopAsync(Ct);
        Assert.False(dispatcher.IsRunning);
        Assert.Equal(AutomationDomain.BuiltInRules, gate.Owner);
    }

    [Fact]
    public void RuleStore_CrudMoveBatchAndDefaults_Work()
    {
        var store = new InMemoryAutomationRuleStore();
        var defaults = store.Snapshot(AutomationDomain.WebHook);
        Assert.Equal(2, defaults.Count);
        Assert.Equal(1, defaults[0].Order);
        Assert.Equal(2, defaults[1].Order);

        var added = store.Add(AutomationDomain.WebHook, "  ", "  ");
        Assert.Equal("未命名规则", added.Name);
        Assert.Equal("http", added.Match);
        Assert.Equal(3, added.Order);

        var moved = store.Move(added.Id, -1);
        Assert.True(moved);
        var afterMove = store.Snapshot(AutomationDomain.WebHook);
        Assert.Equal(added.Id, afterMove[1].Id);
        Assert.Equal(3, afterMove.Count);
        Assert.Equal(1, afterMove[0].Order);
        Assert.Equal(2, afterMove[1].Order);
        Assert.Equal(3, afterMove[2].Order);
        Assert.False(store.Move(afterMove[0].Id, -1));

        Assert.Equal(1, store.SetEnabled([added.Id], false));
        Assert.Equal(0, store.SetEnabled([added.Id], false));
        Assert.False(store.Snapshot(AutomationDomain.WebHook).Single(rule => rule.Id == added.Id).Enabled);

        Assert.True(store.Update(added with { Name = "改名", Enabled = true }));
        var updated = store.Snapshot(AutomationDomain.WebHook).Single(rule => rule.Id == added.Id);
        Assert.Equal("改名", updated.Name);
        Assert.Equal(2, updated.Order);

        Assert.Equal(1, store.RemoveMany([added.Id, Guid.NewGuid()]));
        Assert.Equal(2, store.Snapshot(AutomationDomain.WebHook).Count);
        Assert.True(store.Remove(defaults[0].Id));
        var remaining = store.Snapshot(AutomationDomain.WebHook);
        Assert.Single(remaining);
        Assert.Equal(1, remaining[0].Order);

        store.RestoreDefaults(AutomationDomain.WebHook);
        Assert.Equal(2, store.Snapshot(AutomationDomain.WebHook).Count);
        Assert.Equal(2, store.Snapshot(AutomationDomain.Forwarder).Count);
    }

    [Fact]
    public async Task Service_PersistsSettings_ValidatesBudget_AndRestoresBuiltInRules()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "config", "automation.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var gate = new AutomationGate();
        using var http = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var webHook = new WebHookDispatcher(clock, log, gate, new AutomationBudget(clock: clock), http);
        var forwarder = new ForwarderDispatcher(clock, log, gate, http);
        var store = new InMemoryAutomationRuleStore();
        var service = new AutomationService(gate, webHook, forwarder, store, log, path);

        var loaded = await service.LoadAsync(Ct);
        Assert.Equal(string.Empty, loaded.WebHookTarget);
        Assert.Equal(4, loaded.ForwarderConcurrency);
        Assert.Equal(10000, loaded.ForwarderQueueCapacity);

        var badUrl = await Assert.ThrowsAsync<NetLensException>(() => service.SaveSettingsAsync(loaded with { ForwarderTarget = "not a url" }, Ct));
        Assert.Equal("automation.invalid_url", badUrl.Code);
        var badConcurrency = await Assert.ThrowsAsync<NetLensException>(() => service.SaveSettingsAsync(loaded with { ForwarderConcurrency = 17 }, Ct));
        Assert.Equal("automation.invalid_concurrency", badConcurrency.Code);
        var badQueue = await Assert.ThrowsAsync<NetLensException>(() => service.SaveSettingsAsync(loaded with { ForwarderQueueCapacity = 0 }, Ct));
        Assert.Equal("automation.invalid_queue_capacity", badQueue.Code);
        Assert.Equal(string.Empty, service.Settings.ForwarderTarget);

        var saved = await service.SaveSettingsAsync(
            new AutomationSettings("https://example.com/hook", "https://example.com/fwd", 8, 5000),
            Ct);
        Assert.Equal(8, saved.ForwarderConcurrency);
        Assert.True(File.Exists(path));

        var reloaded = new AutomationService(gate, webHook, forwarder, store, log, path);
        var fromDisk = await reloaded.LoadAsync(Ct);
        Assert.Equal("https://example.com/hook", fromDisk.WebHookTarget);
        Assert.Equal("https://example.com/fwd", fromDisk.ForwarderTarget);
        Assert.Equal(8, fromDisk.ForwarderConcurrency);
        Assert.Equal(5000, fromDisk.ForwarderQueueCapacity);

        var badStart = await Assert.ThrowsAsync<NetLensException>(() => service.StartWebHookAsync("ftp://x", Ct));
        Assert.Equal("automation.invalid_url", badStart.Code);

        await service.StartWebHookAsync("https://example.com/hook2", Ct);
        Assert.True(webHook.IsRunning);
        var snapshot = service.Snapshot();
        Assert.True(snapshot.WebHookRunning);
        Assert.Equal("WebHook", snapshot.OwnerLabel);
        Assert.Equal("https://example.com/hook2", service.Settings.WebHookTarget);

        // 转发器启动被互斥门拒绝，旧配置保留。
        var conflict = await Assert.ThrowsAsync<NetLensException>(() => service.StartForwarderAsync("https://example.com/fwd", 2, 100, Ct));
        Assert.Equal("automation.domain_conflict", conflict.Code);

        service.AddRule(AutomationDomain.WebHook, "自定义规则", "http.request.method == GET");
        Assert.Equal(3, service.RulesOf(AutomationDomain.WebHook).Count);
        var exported = service.ExportRules(AutomationDomain.WebHook);
        Assert.Contains("自定义规则", exported, StringComparison.Ordinal);

        var invalidJson = Assert.Throws<NetLensException>(() => service.ImportRules(AutomationDomain.Forwarder, "{not-array"));
        Assert.Equal("automation.invalid_rules_json", invalidJson.Code);
        var imported = service.ImportRules(AutomationDomain.Forwarder, "[{\"name\":\"导入规则\",\"match\":\"tls\",\"enabled\":false},null]");
        Assert.Equal(1, imported);
        Assert.Contains(service.RulesOf(AutomationDomain.Forwarder), rule => rule.Name == "导入规则" && !rule.Enabled);

        await service.RestoreBuiltInRulesAsync(Ct);
        Assert.False(webHook.IsRunning);
        Assert.Equal(AutomationDomain.BuiltInRules, service.Owner);
        Assert.Equal(2, service.RulesOf(AutomationDomain.WebHook).Count);
        Assert.Equal(2, service.RulesOf(AutomationDomain.Forwarder).Count);

        await service.StartForwarderAsync("https://example.com/fwd2", 2, 50, Ct);
        Assert.True(forwarder.IsRunning);
        Assert.Equal("https://example.com/fwd2", service.Settings.ForwarderTarget);
        await service.StopForwarderAsync(Ct);
        Assert.False(forwarder.IsRunning);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-automation-tests-" + Guid.NewGuid().ToString("N"));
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
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = responder(request);
            // 用例自带响应体时保留（外部决策要读回 decision），否则给默认 {"ok":true}。
            response.Content ??= new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json");
            return Task.FromResult(response);
        }
    }
}
