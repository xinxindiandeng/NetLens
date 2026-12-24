namespace NetLens.Services.Tests;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Models;
using NetLens.Modules.Rules;
using Xunit;

/// <summary>
/// 应用层重写引擎（主文档 §4.5 <c>RewriteEngine</c> / <c>RuleConditionMatcher</c> / <c>RewriteActions</c>）：
/// 请求重写（方法/URL/头/体）、响应重写（状态码/头/体）、规则优先级与 <c>ContinueAfterMatch</c>、
/// 禁用/非应用平面/阶段不匹配规则跳过、条件组合（主机通配/方法/路径正则/头/体/状态码/And/Or/Not）、
/// 单条一次性规则执行（<c>ProxyRewrite</c> 通道）。
/// </summary>
public sealed class RewriteEngineTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ApplyRequestAsync_RewritesMethodUrlHeadersAndBody()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        string[] headersToRemove = ["X-Debug"];
        var action = new ActionDescriptor(
            "rewrite-request",
            JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["method"] = "POST",
                ["url"] = "https://api.example.com/v2/items?page=2",
                ["headers"] = new Dictionary<string, string> { ["X-Token"] = "abc" },
                ["headersToRemove"] = headersToRemove,
                ["body"] = "patched",
            }));
        await store.UpsertAsync(
            Rule("rewrite-api", 10, RulePhase.Request, new RuleCondition { HostPattern = "*.example.com", PathRegex = "^/v1/items" }, [action]),
            ct);
        var engine = new RewriteEngine(store, new FakeClock(Start));
        var request = Request("GET", "http", "api.example.com", "/v1/items", "id=1");
        request.Headers.Set("X-Debug", "1");
        request.Headers.Set("Content-Length", "3");
        var context = new HttpExchangeContext(11, 5, null, request);

        var outcome = await engine.ApplyRequestAsync(context, ct);

        Assert.Equal(ActionOutcome.Modified, outcome.Outcome);
        Assert.True(outcome.IsModified);
        var rewritten = outcome.Request!;
        Assert.Equal("POST", rewritten.Method);
        Assert.Equal("https", rewritten.Scheme);
        Assert.Equal("api.example.com", rewritten.Host);
        Assert.Equal("/v2/items", rewritten.Path);
        Assert.Equal("page=2", rewritten.QueryString);
        Assert.Equal("abc", rewritten.Headers.Get("X-Token"));
        Assert.False(rewritten.Headers.Contains("X-Debug"));
        Assert.Equal("7", rewritten.Headers.Get("Content-Length"));
        Assert.Equal("patched", rewritten.Body.AsText());
        Assert.Equal(BodySource.Modified, rewritten.Body.Source);
        Assert.Equal(7, rewritten.Body.RawLength);

        // 原请求对象不被就地修改
        Assert.Equal("GET", request.Method);
        Assert.Null(request.Headers.Get("X-Token"));
        Assert.Equal("1", request.Headers.Get("X-Debug"));

        var mutation = Assert.Single(outcome.Mutations);
        Assert.Equal(MutationPlane.Application, mutation.Plane);
        Assert.Equal("rewrite-api", mutation.RuleName);
        Assert.Equal("rewrite-request: method, url, headers, body", mutation.Summary);
        Assert.Equal(mutation.Summary, outcome.Summary);
    }

    [Fact]
    public async Task ApplyRequestAsync_RespectsPriorityAndContinueAfterMatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var high = Rule("high", 100, RulePhase.Request, new RuleCondition(), [HeaderAction(("X-A", "1"))], continueAfterMatch: false);
        await store.UpsertAsync(high, ct);
        await store.UpsertAsync(Rule("low", 10, RulePhase.Request, new RuleCondition(), [HeaderAction(("X-B", "2"))]), ct);
        var engine = new RewriteEngine(store, new FakeClock(Start));
        var context = new HttpExchangeContext(1, 1, null, Request("GET", "http", "h.test", "/", string.Empty));

        var stop = await engine.ApplyRequestAsync(context, ct);

        Assert.Equal(ActionOutcome.Modified, stop.Outcome);
        Assert.Equal("1", stop.Request!.Headers.Get("X-A"));
        Assert.False(stop.Request.Headers.Contains("X-B"));
        Assert.Single(stop.Mutations);

        await store.UpsertAsync(high with { ContinueAfterMatch = true }, ct);
        var both = await engine.ApplyRequestAsync(context, ct);

        Assert.Equal("1", both.Request!.Headers.Get("X-A"));
        Assert.Equal("2", both.Request.Headers.Get("X-B"));
        Assert.Equal(2, both.Mutations.Count);
        Assert.Contains("rewrite-request: headers", both.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyRequestAsync_SkipsDisabledNonAppPlaneAndWrongPhaseRules()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        await store.UpsertAsync(
            Rule("disabled", 100, RulePhase.Request, new RuleCondition(), [HeaderAction(("X-A", "1"))], enabled: false),
            ct);
        await store.UpsertAsync(
            Rule("raw", 90, RulePhase.Packet, new RuleCondition(), [HeaderAction(("X-B", "2"))], scope: RuleScope.RawPlane),
            ct);
        await store.UpsertAsync(
            Rule("response", 80, RulePhase.Response, new RuleCondition(), [HeaderAction(("X-C", "3"))]),
            ct);
        var engine = new RewriteEngine(store, new FakeClock(Start));
        var context = new HttpExchangeContext(1, 1, null, Request("GET", "http", "h.test", "/", string.Empty));

        var outcome = await engine.ApplyRequestAsync(context, ct);

        Assert.Equal(ActionOutcome.NoMatch, outcome.Outcome);
        Assert.False(outcome.IsModified);
        Assert.Empty(outcome.Mutations);
        Assert.Equal("no rule matched", outcome.Summary);
        Assert.Same(context.Request, outcome.Request);

        var noStore = new RewriteEngine(store: null, clock: new FakeClock(Start));
        var empty = await noStore.ApplyRequestAsync(context, ct);
        Assert.Equal(ActionOutcome.NoMatch, empty.Outcome);
    }

    [Fact]
    public async Task ApplyResponseAsync_RewritesStatusHeadersAndBody()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var action = new ActionDescriptor(
            "rewrite-response",
            JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["statusCode"] = 200,
                ["reasonPhrase"] = "OK",
                ["headers"] = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
                ["body"] = "{\"ok\":true}",
            }));
        await store.UpsertAsync(
            Rule(
                "rewrite-error",
                50,
                RulePhase.Response,
                new RuleCondition { MinStatus = 500, MaxStatus = 599, ResponseBodyRegex = "error" },
                [action]),
            ct);
        var engine = new RewriteEngine(store, new FakeClock(Start));
        var request = Request("GET", "https", "api.example.com", "/v1/items", string.Empty);
        var response = new HttpResponseData(
            503,
            "Service Unavailable",
            "HTTP/1.1",
            new HttpHeaders(),
            new BodyPayload(Encoding.UTF8.GetBytes("upstream error"), "text/plain"),
            Start,
            true);
        var context = new HttpExchangeContext(12, 5, null, request, response);

        var requestPhase = await engine.ApplyRequestAsync(context, ct);
        Assert.Equal(ActionOutcome.NoMatch, requestPhase.Outcome);

        var outcome = await engine.ApplyResponseAsync(context, ct);

        Assert.Equal(ActionOutcome.Modified, outcome.Outcome);
        var rewritten = outcome.Response!;
        Assert.Equal(200, rewritten.StatusCode);
        Assert.Equal("OK", rewritten.ReasonPhrase);
        Assert.Equal("application/json", rewritten.Headers.Get("Content-Type"));
        Assert.Equal("{\"ok\":true}", rewritten.Body.AsText());
        Assert.Equal(BodySource.Modified, rewritten.Body.Source);
        Assert.True(rewritten.IsComplete);
        Assert.Same(request, outcome.Request);
        var mutation = Assert.Single(outcome.Mutations);
        Assert.Equal("rewrite-response: status, reason, headers, body", mutation.Summary);
        Assert.Equal(503, response.StatusCode);
    }

    [Fact]
    public void RuleConditionMatcher_CombinesConditions()
    {
        var request = Request("POST", "https", "api.example.com", "/v1/orders", "x=1", "hello world");
        request.Headers.Set("Authorization", "Bearer token-123");
        request.Headers.Set("X-Trace", "abc-42");
        var responseHeaders = new HttpHeaders();
        responseHeaders.Set("Content-Type", "application/json");
        var response = new HttpResponseData(
            201,
            "Created",
            "HTTP/1.1",
            responseHeaders,
            new BodyPayload(Encoding.UTF8.GetBytes("{\"id\":7}"), "application/json"),
            Start,
            true);
        var context = new HttpExchangeContext(1, 1, null, request, response);

        var full = new RuleCondition
        {
            HostPattern = "api.*.com",
            Method = "post",
            PathRegex = "^/v1/orders\\?x=\\d+$",
            RequestHeaders =
            [
                new HeaderCondition("Authorization", "^Bearer ", IsRegex: true),
                new HeaderCondition("X-Trace", "abc-42"),
                new HeaderCondition("X-Missing", MustExist: false),
            ],
            RequestBodyRegex = "hello",
            MinStatus = 200,
            MaxStatus = 299,
            ResponseHeaders = [new HeaderCondition("Content-Type", "application/json")],
        };

        Assert.True(RuleConditionMatcher.Matches(null, context));
        Assert.True(RuleConditionMatcher.Matches(full, context));
        Assert.False(RuleConditionMatcher.Matches(full with { HostPattern = "other.com" }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { Method = "GET" }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { PathRegex = "^/v2" }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { RequestBodyRegex = "absent" }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { MinStatus = 400 }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { MaxStatus = 199 }, context));
        Assert.False(RuleConditionMatcher.Matches(
            full with { RequestHeaders = [new HeaderCondition("X-Missing")] },
            context));
        Assert.False(RuleConditionMatcher.Matches(
            full with { ResponseHeaders = [new HeaderCondition("X-Other")] },
            context));
        Assert.True(RuleConditionMatcher.Matches(full with { And = new RuleCondition { Method = "POST" } }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { Or = new RuleCondition { Method = "DELETE" } }, context));
        Assert.False(RuleConditionMatcher.Matches(full with { Not = new RuleCondition { Method = "POST" } }, context));
        Assert.True(RuleConditionMatcher.Matches(full with { Not = new RuleCondition { Method = "DELETE" } }, context));

        // 带端口主机名也可匹配
        var withPort = new HttpExchangeContext(1, 1, null, Request("GET", "http", "api.example.com:8443", "/", string.Empty));
        Assert.True(RuleConditionMatcher.Matches(new RuleCondition { HostPattern = "api.example.com" }, withPort));
        Assert.True(RuleConditionMatcher.Matches(new RuleCondition { HostPattern = "api.example.com:8443" }, withPort));

        // 响应条件在无响应上下文时不匹配
        Assert.False(RuleConditionMatcher.Matches(new RuleCondition { MinStatus = 200 }, new HttpExchangeContext(1, 1, null, request)));
    }

    [Fact]
    public async Task ApplyRuleAsync_ExecutesOneOffRuleWithoutTouchingStore()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRuleStore();
        var engine = new RewriteEngine(store, new FakeClock(Start));
        var context = new HttpExchangeContext(3, 2, null, Request("GET", "http", "h.test", "/old", "a=1"));
        var rule = new RuleDefinition
        {
            Id = Guid.NewGuid(),
            Name = "modification:one-shot",
            Enabled = true,
            Priority = int.MinValue,
            Scope = RuleScope.AppPlane,
            Phase = RulePhase.Request,
            Condition = new RuleCondition(),
            Actions =
            [
                new ActionDescriptor(
                    "rewrite-request",
                    JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["url"] = "/new?b=2", ["body"] = "x" })),
            ],
            ContinueAfterMatch = false,
        };

        var outcome = await engine.ApplyRuleAsync(context, rule, ct);

        Assert.Equal(ActionOutcome.Modified, outcome.Outcome);
        Assert.Equal("/new", outcome.Request!.Path);
        Assert.Equal("b=2", outcome.Request.QueryString);
        Assert.Equal("x", outcome.Request.Body.AsText());
        var mutation = Assert.Single(outcome.Mutations);
        Assert.Equal(rule.Id.ToString("N"), mutation.RuleId);
        Assert.Equal("modification:one-shot", mutation.RuleName);
        Assert.Empty(store.Snapshot());

        Assert.Equal(ActionOutcome.NoMatch, (await engine.ApplyRuleAsync(context, rule with { Enabled = false }, ct)).Outcome);
        Assert.Equal(ActionOutcome.NoMatch, (await engine.ApplyRuleAsync(context, rule with { Scope = RuleScope.RawPlane }, ct)).Outcome);
        Assert.Equal(
            ActionOutcome.NoMatch,
            (await engine.ApplyRuleAsync(context, rule with { Condition = new RuleCondition { HostPattern = "other.test" } }, ct)).Outcome);
    }

    [Fact]
    public async Task ApplyRuleAsync_IgnoresUnknownActionsAndNoOpEdits()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new RewriteEngine(clock: new FakeClock(Start));
        var context = new HttpExchangeContext(3, 2, null, Request("GET", "http", "h.test", "/same", string.Empty));
        var baseRule = new RuleDefinition
        {
            Id = Guid.NewGuid(),
            Name = "noop",
            Enabled = true,
            Scope = RuleScope.AppPlane,
            Phase = RulePhase.Request,
            Condition = new RuleCondition(),
        };

        var unknown = await engine.ApplyRuleAsync(
            context,
            baseRule with { Actions = [new ActionDescriptor("unknown-action", JsonSerializer.SerializeToElement(new { a = 1 }))] },
            ct);
        Assert.Equal(ActionOutcome.NoMatch, unknown.Outcome);

        var sameMethod = await engine.ApplyRuleAsync(
            context,
            baseRule with
            {
                Actions =
                [
                    new ActionDescriptor(
                        "rewrite-request",
                        JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["method"] = "GET" })),
                ],
            },
            ct);
        Assert.Equal(ActionOutcome.NoMatch, sameMethod.Outcome);

        var responseOnly = await engine.ApplyRuleAsync(
            context,
            baseRule with
            {
                Phase = RulePhase.Response,
                Actions =
                [
                    new ActionDescriptor(
                        "rewrite-response",
                        JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["statusCode"] = 200 })),
                ],
            },
            ct);
        Assert.Equal(ActionOutcome.NoMatch, responseOnly.Outcome);
    }

    private static RuleDefinition Rule(
        string name,
        int priority,
        RulePhase phase,
        RuleCondition condition,
        IReadOnlyList<ActionDescriptor> actions,
        bool continueAfterMatch = true,
        bool enabled = true,
        RuleScope scope = RuleScope.AppPlane) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Enabled = enabled,
            Priority = priority,
            Scope = scope,
            Phase = phase,
            Condition = condition,
            Actions = actions,
            ContinueAfterMatch = continueAfterMatch,
        };

    private static ActionDescriptor HeaderAction(params (string Name, string Value)[] pairs)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in pairs)
        {
            map[name] = value;
        }

        return new ActionDescriptor(
            "rewrite-request",
            JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["headers"] = map }));
    }

    private static HttpRequestData Request(
        string method,
        string scheme,
        string host,
        string path,
        string query,
        string body = "") =>
        new(
            method,
            scheme,
            host,
            path,
            query,
            "HTTP/1.1",
            new HttpHeaders(),
            body.Length == 0 ? BodyPayload.Empty : new BodyPayload(Encoding.UTF8.GetBytes(body), "text/plain"),
            Start);
}
