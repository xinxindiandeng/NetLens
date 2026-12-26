namespace NetLens.Services.Tests;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Knowledge;
using NetLens.Modules.Plugins;
using NetLens.Modules.Rules;
using NetLens.Modules.Proxy;
using NetLens.Services.Knowledge;
using NetLens.Services.LocalServices;
using NetLens.Services.Plugins;
using NetLens.Services.Proxy;
using NetLens.Services.Rules;
using Xunit;

/// <summary>
/// 第三块余项（规则面板用例 / 取值器用例 / 统计 / 本地服务用例 / 工具箱用例）与第四块余项
/// （知识服务门面 / 插件服务与用例 / 格式中心）的行为测试。
/// </summary>
public sealed class WorkbenchFeatureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RulePanelUseCases_ManageRulesByTag_FilterPanelAndValidate()
    {
        var runner = new UseCaseRunner();
        var rules = new RuleService(new InMemoryRuleStore(), new BreakpointManager());
        var intercept = new ManageInterceptRulesUseCase(rules, runner);
        var modifier = new ManageModifierRulesUseCase(rules, runner);

        var saved = await intercept.SaveAsync(new SavePanelRuleCommand(Guid.Empty, "拦截 API", ["/api/.*"]), Ct);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("拦截 API", saved.Value!.Name);

        var listed = await intercept.ListAsync(Ct);
        Assert.True(listed.IsSuccess);
        var single = Assert.Single(listed.Value!);
        Assert.Equal("拦截 API", single.Name);
        Assert.True(single.Enabled);

        Assert.True((await intercept.SetEnabledAsync(new SetPanelRuleEnabledCommand(single.Id, false), Ct)).IsSuccess);
        Assert.False(Assert.Single((await intercept.ListAsync(Ct)).Value!).Enabled);

        var modifierList = await modifier.ListAsync(Ct);
        Assert.True(modifierList.IsSuccess);
        Assert.Empty(modifierList.Value!);

        var invalidModifier = await modifier.SaveAsync(new SavePanelRuleCommand(Guid.Empty, "坏修改器", ["cookie", "替换", "x"]), Ct);
        Assert.False(invalidModifier.IsSuccess);
        Assert.Equal("app.rule.invalid_panel_rule", invalidModifier.Error!.Code);
        Assert.Equal(ErrorKind.Validation, invalidModifier.Error.Kind);

        var deleted = await intercept.DeleteAsync(new DeletePanelRuleCommand(single.Id), Ct);
        Assert.True(deleted.IsSuccess);
        Assert.Empty((await intercept.ListAsync(Ct)).Value!);
    }

    [Fact]
    public async Task ValueLibraryUseCase_SavesEvaluatesExportsAndImports()
    {
        var runner = new UseCaseRunner();
        var useCase = new ManageValueLibraryUseCase(runner);

        var literal = await useCase.SaveAsync(new SaveValueItemCommand(new ValueItemDto("greeting", "literal", ValueKind: "text", Content: "Hello")), Ct);
        Assert.True(literal.IsSuccess, literal.Error?.Message);
        var packet = await useCase.SaveAsync(new SaveValueItemCommand(new ValueItemDto("first", "packet", Offset: 0, Length: 1, ValueKind: "bytearray")), Ct);
        Assert.True(packet.IsSuccess, packet.Error?.Message);

        var bad = await useCase.SaveAsync(new SaveValueItemCommand(new ValueItemDto("", "literal", Content: "x")), Ct);
        Assert.False(bad.IsSuccess);
        Assert.Equal("app.values.invalid_name", bad.Error!.Code);
        var badKind = await useCase.SaveAsync(new SaveValueItemCommand(new ValueItemDto("x", "magic")), Ct);
        Assert.Equal("app.values.invalid_kind", badKind.Error!.Code);

        var evaluated = await useCase.EvaluateAsync(new EvaluateValuesCommand(PacketHex: "48 69"), Ct);
        Assert.True(evaluated.IsSuccess, evaluated.Error?.Message);
        Assert.Equal(2, evaluated.Value!.Count);
        Assert.All(evaluated.Value!, item => Assert.True(item.Success, item.Error));

        var badHex = await useCase.EvaluateAsync(new EvaluateValuesCommand(PacketHex: "zz"), Ct);
        Assert.Equal("app.values.invalid_packet", badHex.Error!.Code);
        var missingName = await useCase.EvaluateAsync(new EvaluateValuesCommand(Name: "nope"), Ct);
        Assert.Equal("app.values.not_found", missingName.Error!.Code);

        var exported = await useCase.ExportAsync(Ct);
        Assert.True(exported.IsSuccess);
        var imported = await useCase.ImportAsync(new ImportValueSetCommand(exported.Value!), Ct);
        Assert.True(imported.IsSuccess, imported.Error?.Message);
        Assert.Equal(2, imported.Value);
        Assert.Equal(2, (await useCase.ListAsync(Ct)).Value!.Count);

        var badImport = await useCase.ImportAsync(new ImportValueSetCommand("not-json"), Ct);
        Assert.Equal("app.values.invalid_document", badImport.Error!.Code);
        Assert.True((await useCase.DeleteAsync(new DeleteValueItemCommand("greeting"), Ct)).Value);
        Assert.False((await useCase.DeleteAsync(new DeleteValueItemCommand("greeting"), Ct)).Value);
    }

    [Fact]
    public async Task ControlLocalServiceUseCase_StartsStopsAndRejectsUnknown()
    {
        var runner = new UseCaseRunner();
        var api = new LocalApiService();
        var mcp = new McpServerService();
        using var server = new HttpProxyServer();
        using var ca = new CertificateAuthority(new CaOptions(StoreDir: Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"))));
        using var proxy = new ProxyService(server, ca, new NoopSystemProxy());
        var useCase = new ControlLocalServiceUseCase(api, mcp, proxy, runner);

        var started = await useCase.ExecuteAsync(new ControlLocalServiceCommand("api", true, Port: 0), Ct);
        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.True(started.Value!.Running);
        Assert.True(started.Value.Port > 0);
        var status = await useCase.GetStatusAsync("api", Ct);
        Assert.True(status.Value!.Running);
        var stopped = await useCase.ExecuteAsync(new ControlLocalServiceCommand("api", false), Ct);
        Assert.False(stopped.Value!.Running);

        var mcpStart = await useCase.ExecuteAsync(new ControlLocalServiceCommand("mcp", true, Port: 0), Ct);
        Assert.True(mcpStart.IsSuccess, mcpStart.Error?.Message);
        Assert.True(mcpStart.Value!.Running);
        Assert.True((await useCase.ExecuteAsync(new ControlLocalServiceCommand("mcp", false), Ct)).IsSuccess);

        var badProxy = await useCase.ExecuteAsync(new ControlLocalServiceCommand("proxy", true, Port: 0), Ct);
        Assert.False(badProxy.IsSuccess);
        Assert.Equal("app.local_service.invalid_port", badProxy.Error!.Code);

        var unknown = await useCase.GetStatusAsync("bogus", Ct);
        Assert.False(unknown.IsSuccess);
        Assert.Equal("app.local_service.unknown", unknown.Error!.Code);
    }

    [Fact]
    public async Task RunToolUseCase_DelegatesToInvoker_AndMapsFormatException()
    {
        var runner = new UseCaseRunner();
        var invoker = new RecordingInvoker();
        var useCase = new RunToolUseCase(invoker, runner);

        var empty = await useCase.ExecuteAsync(new RunToolCommand("  ", "x"), Ct);
        Assert.False(empty.IsSuccess);
        Assert.Equal("app.tool.invalid_input", empty.Error!.Code);

        var ok = await useCase.ExecuteAsync(new RunToolCommand("hex", "Hello"), Ct);
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        Assert.Equal("hex", ok.Value!.ToolId);
        Assert.Equal("OK:Hello", ok.Value.Output);

        invoker.Throw = true;
        var failed = await useCase.ExecuteAsync(new RunToolCommand("hex", "bad"), Ct);
        Assert.False(failed.IsSuccess);
        Assert.Equal("app.tool.invalid_input", failed.Error!.Code);
        Assert.Equal(ErrorKind.Validation, failed.Error.Kind);
    }

    [Fact]
    public async Task PackKnowledgeService_AnswersOffline_RecordsLogsAndRejectsBadPacket()
    {
        var log = new CollectingLogSink();
        var service = new PackKnowledgeService(new BuiltInKnowledgeBase(), new PacketTraitCatalog(), ai: null, clock: new FakeClock(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero)), log: log);

        var answer = await service.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Search, Question: "HTTP"), Ct);
        Assert.NotNull(answer);
        Assert.False(string.IsNullOrWhiteSpace(answer.Answer));
        Assert.Equal(KnowledgeAnswerSource.Offline, answer.Source);
        Assert.False(answer.UsedLlm);
        Assert.True(log.HasEvent("KNW-1001"));

        var bad = await service.GetTraitsAsync(0, Ct);
        Assert.False(bad.IsSuccess);
        Assert.Equal("knowledge.invalid_packet", bad.Error!.Code);
        Assert.NotNull(service.GetGaps(5));
    }

    [Fact]
    public async Task ManagePluginsUseCase_ListsDiscoversAndValidatesIds()
    {
        var root = Path.Combine(Path.GetTempPath(), "netlens-services-plugin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var manager = new PluginManager(root, log: NullLogSink.Instance, grantsPath: Path.Combine(root, "grants.json"));
            var useCase = new ManagePluginsUseCase(new PluginService(manager), new UseCaseRunner());

            var list = await useCase.ListAsync(Ct);
            Assert.True(list.IsSuccess);
            Assert.Empty(list.Value!);

            var discovered = await useCase.DiscoverAsync(Ct);
            Assert.True(discovered.IsSuccess);
            Assert.Empty(discovered.Value!);

            var badEnable = await useCase.SetEnabledAsync(new SetPluginEnabledCommand("  ", true), Ct);
            Assert.False(badEnable.IsSuccess);
            Assert.Equal("app.plugins.invalid_id", badEnable.Error!.Code);

            var badLoad = await useCase.LoadAsync(new LoadPluginCommand(""), Ct);
            Assert.Equal("app.plugins.invalid_id", badLoad.Error!.Code);
            var badGrant = await useCase.GrantPermissionsAsync(new GrantPluginPermissionsCommand("demo", null!), Ct);
            Assert.Equal("app.plugins.invalid_permissions", badGrant.Error!.Code);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败忽略。
            }
        }
    }

    [Fact]
    public async Task PacketFormatRegistry_AndPluginFormatHub_EnforceOwnersAndUnknownFormats()
    {
        var registry = new PacketFormatRegistry();
        var format = new StubFormat();
        Assert.True(registry.Register(format, "plugin:demo"));
        Assert.Equal(1, registry.Count);
        Assert.Equal("plugin:demo", registry.All[0].Owner);
        Assert.Equal("plugin.demo.custom", registry.DetectByMagic([1, 2, 3]));
        Assert.True(registry.TryGet("plugin.demo.custom", out var found));
        Assert.Same(format, found);

        Assert.False(registry.Register(new StubFormat("bad.id"), "plugin:demo"));
        Assert.False(registry.Unregister("plugin.demo.custom", "plugin:other"));
        Assert.True(registry.Unregister("plugin.demo.custom", "plugin:demo"));
        Assert.Equal(0, registry.Count);

        var hub = new PluginFormatHub(registry);
        var unknown = await hub.SaveAsync("plugin.demo.custom", new PacketFormatWriteOptions(), Stream.Null, Ct);
        Assert.False(unknown.IsSuccess);
        Assert.Equal("plugin.format.unknown", unknown.Error!.Code);
        Assert.Equal(ErrorKind.NotFound, unknown.Error.Kind);
    }

    [Fact]
    public async Task PackKnowledgeService_PolishesWithLlm_AndFallsBackWhenProviderDegrades()
    {
        var log = new CollectingLogSink();
        var engine = new StubAiEngine();
        var service = new PackKnowledgeService(
            new BuiltInKnowledgeBase(),
            new PacketTraitCatalog(),
            engine,
            new FakeClock(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero)),
            log);

        var query = new PacketKnowledgeQuery(KnowledgeQueryMode.Search, Question: "HTTP", AllowLlm: true);
        var polished = await service.QueryAsync(query, Ct);
        Assert.True(polished.UsedLlm, polished.Answer);
        Assert.Equal(KnowledgeAnswerSource.LlmPolished, polished.Source);
        Assert.Contains("润色回答", polished.Answer);
        Assert.NotEmpty(polished.Citations);

        engine.Degrade = true;
        var fallback = await service.QueryAsync(query, Ct);
        Assert.False(fallback.UsedLlm);
        Assert.Equal(KnowledgeAnswerSource.LlmFallback, fallback.Source);
        Assert.True(log.HasEvent("KNW-2004"));
    }

    private sealed class StubAiEngine : IAiEngine
    {
        public bool Degrade { get; set; }

        public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct) =>
            Task.FromResult(Degrade
                ? new AiAnswer("离线回退", FromAi: false, ErrorCode: "AI-2001")
                : new AiAnswer("润色回答 [1]", FromAi: true, Model: "stub"));
    }

    private sealed class NoopSystemProxy : ISystemProxy
    {
        public Task<SystemProxyState> GetStateAsync(CancellationToken ct) =>
            Task.FromResult(new SystemProxyState(false, null, null));

        public Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct) =>
            Task.FromResult(new SystemProxySnapshot(null, false, DateTimeOffset.UnixEpoch));

        public Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class RecordingInvoker : IToolInvoker
    {
        public bool Throw { get; set; }

        public ValueTask<string> InvokeAsync(ToolboxInvokeRequest request, CancellationToken ct = default)
        {
            if (Throw)
            {
                throw new FormatException("工具输入非法。");
            }

            return ValueTask.FromResult($"OK:{request.Input}");
        }
    }

    private sealed class StubFormat(string id = "plugin.demo.custom") : IPacketFormat
    {
        public string FormatId { get; } = id;

        public string DisplayName => "演示格式";

        public string FileExtension => "demo";

        public PacketFormatCapabilities Capabilities { get; } = new(CanRead: true, CanWrite: true);

        public bool CanRead(ReadOnlySpan<byte> magic) => true;
    }
}
