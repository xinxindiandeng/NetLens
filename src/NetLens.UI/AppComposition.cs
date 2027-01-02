namespace NetLens.UI;

using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Diagnostics;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Scheduling;
using NetLens.Kernel.WeChat;
using NetLens.Kernel.Workspaces;
using NetLens.Modules.Ai;
using NetLens.Modules.Automation;
using NetLens.Modules.Capture;
using NetLens.Modules.Classification;
using NetLens.Modules.Dissection;
using NetLens.Modules.Filtering;
using NetLens.Modules.Flows;
using NetLens.Modules.Proxy;
using NetLens.Modules.Realtime;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Modules.Storage.Sqlite;
using NetLens.Modules.Knowledge;
using NetLens.Modules.Plugins;
using NetLens.Modules.TShark;
using NetLens.Modules.Toolbox;
using NetLens.Modules.Update;
using NetLens.Modules.WeChat;
using NetLens.Modules.DeviceBridge;
using NetLens.Services.Device;
using NetLens.Services.Ai;
using NetLens.Services.Ai.Tools;
using NetLens.Services.Analysis;
using NetLens.Services.Applications;
using NetLens.Services.Automation;
using NetLens.Services.ContextMenu;
using NetLens.Services.Binary;
using NetLens.Services.Capture;
using NetLens.Services.Classification;
using NetLens.Services.Codec;
using NetLens.Services.Correlation;
using NetLens.Services.Data;
using NetLens.Services.Diagnostics;
using NetLens.Services.Exporting;
using NetLens.Services.Filtering;
using NetLens.Services.Follow;
using NetLens.Services.Knowledge;
using NetLens.Services.Lineage;
using NetLens.Services.LocalServices;
using NetLens.Services.Modification;
using NetLens.Services.Bookmarks;
using NetLens.Services.Notes;
using NetLens.Services.Plugins;
using NetLens.Services.Proxy;
using NetLens.Services.Query;
using NetLens.Services.Realtime;
using NetLens.Services.Recapture;
using NetLens.Services.Replay;
using NetLens.Services.Rules;
using NetLens.Services.Scheduling;
using NetLens.Services.Session;
using NetLens.Services.Statistics;
using NetLens.Services.Update;
using NetLens.Services.WeChat;
using NetLens.UI.Services;

/// <summary>
/// 桌面宿主显式组合根（无反射；ADR-0001）：装配 SQLite 会话库、解析/存储/流模块服务与全部用例；
/// 与 CLI 组合根相互独立（UI 不引用 Cli），只声明 <see cref="HostProfile.Desktop"/> 宿主形态。
/// </summary>
public static class AppComposition
{
    /// <summary>默认数据库路径：<c>%LOCALAPPDATA%/NetLens/netlens.db</c>（可用 <c>--db</c> 或环境变量 <c>NETLENS_DB</c> 覆盖）。</summary>
    public static string DefaultDatabasePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "NetLens", "netlens.db");
    }

    /// <summary>解析数据库路径（显式参数 → 环境变量 → 默认目录）。</summary>
    public static string ResolveDatabasePath(string? databasePath = null)
    {
        if (!string.IsNullOrWhiteSpace(databasePath))
        {
            return Path.GetFullPath(databasePath);
        }

        var fromEnvironment = Environment.GetEnvironmentVariable("NETLENS_DB");
        return string.IsNullOrWhiteSpace(fromEnvironment) ? DefaultDatabasePath() : Path.GetFullPath(fromEnvironment);
    }

    /// <summary>从命令行参数中解析 <c>--db &lt;path&gt;</c> / <c>--db=&lt;path&gt;</c>（其余参数忽略，由 Avalonia 宿主消费）。</summary>
    public static string? ParseDatabaseArgument(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--db", StringComparison.Ordinal) && i + 1 < args.Count)
            {
                return args[i + 1];
            }

            if (arg.StartsWith("--db=", StringComparison.Ordinal))
            {
                return arg["--db=".Length..];
            }
        }

        return null;
    }

    /// <summary>构建桌面宿主组件图。</summary>
    /// <param name="databasePath">SQLite 会话库路径（空则按环境变量/默认目录解析）。</param>
    /// <param name="log">可选日志接收器（缺省丢弃；测试可注入记录器）。</param>
    /// <param name="tSharkFallback">可选的未知协议兜底解析器（缺省检测本机 tshark；未找到则纯内置解析）。</param>
    public static ComponentGraph Build(string? databasePath = null, ILogSink? log = null, IFallbackDissector? tSharkFallback = null)
    {
        RuntimeCapabilities.Current = HostProfile.Desktop;
        var dbPath = ResolveDatabasePath(databasePath);
        var registry = new ComponentRegistry();

        RegisterInfrastructure(registry, dbPath, log);
        RegisterPipeline(registry, tSharkFallback);
        RegisterProxyAndRules(registry);
        RegisterServices(registry);
        RegisterSchedulingAndUpdate(registry, dbPath);
        RegisterUseCases(registry);
        RegisterWeChat(registry, dbPath);
        RegisterViewModels(registry);
        RegisterWorkspace(registry, dbPath);
        RegisterUiServices(registry);
        var graph = registry.Build();
        graph.Get<InMemoryModuleRegistry>().Attach(new ModuleContext(
            graph,
            graph.Get<IModuleRegistry>(),
            new Dictionary<string, object>(),
            graph.Get<ILogSink>(),
            graph.Get<IEventBus>(),
            HostProfile.Desktop));
        return graph;
    }

    private static void RegisterInfrastructure(ComponentRegistry registry, string databasePath, ILogSink? log)
    {
        registry.AddSingleton<IClock>(SystemClock.Instance);
        // 内存环形日志供「日志」面板读取（Debug 起收，WKS-1001 面板切换可见）；外部注入的 sink 仍经扇出接收全部日志。
        // F90：统一经 LogPipeline（脱敏 → 采样 → 异常聚合 → 扇出）并落盘到库目录 logs/（轮转）。
        registry.AddSingleton<RingBufferLogSink>(_ => new RingBufferLogSink(4096, LogLevel.Debug));
        registry.AddSingleton<ILogSink>(ctx => CreateLogSink(ctx.Get<RingBufferLogSink>(), log, databasePath));
        registry.AddSingleton<IEventBus>(ctx => new TypedEventBus(log: ctx.Get<ILogSink>()));
        registry.AddSingleton<IAppEventBus>(ctx => new TypedAppEventBus(log: ctx.Get<ILogSink>()));
        registry.AddSingleton<PacketBufferPool>(_ => new PacketBufferPool());
        registry.AddSingleton<ISessionStore>(ctx => new SqliteSessionStore(databasePath, ctx.Get<PacketBufferPool>(), ctx.Get<IClock>()));
        registry.AddSingleton<INoteStore>(ctx => new SqlitePacketNoteStore(databasePath, ctx.Get<IClock>()));
        registry.AddSingleton<IBookmarkStore>(ctx => new SqlitePacketBookmarkStore(databasePath, ctx.Get<IClock>()));
        registry.AddSingleton<IExporter>(ctx => new PcapngWriter(ctx.Get<ISessionStore>()));
        registry.AddSingleton<ISearchIndex>(_ => new Fts5SearchIndex(databasePath));
    }


    private static LogPipeline CreateLogSink(RingBufferLogSink ring, ILogSink? external, string databasePath)
    {
        var sinks = new List<ILogSink> { ring };
        if (external is not null)
        {
            sinks.Add(external);
        }

        var fileSink = TryCreateFileSink(databasePath);
        if (fileSink is not null)
        {
            sinks.Add(fileSink);
        }

        // 组合根用同步扇出（Async=false）保证日志落点确定性；异步队列由 LogPipeline 默认选项提供。
        return new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Debug, Async: false, Redact: true),
            [new CompositeLogSink(sinks)]);
    }

    private static FileLogSink? TryCreateFileSink(string databasePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            return string.IsNullOrEmpty(directory) ? null : new FileLogSink(Path.Combine(directory, "logs"));
        }
        catch (Exception)
        {
            return null;
        }
    }
    private static void RegisterPipeline(ComponentRegistry registry, IFallbackDissector? tSharkFallback)
    {
        registry.AddSingleton<DissectorPipeline>(ctx =>
        {
            var log = ctx.Get<ILogSink>();
            // 与 CLI 相同策略：先检测 tshark，缺失时静默回退纯内置解析，不阻断桌面启动。
            var fallback = tSharkFallback ?? new TSharkModule(log: log).Fallback;
            return fallback is null
                ? DissectorPipelineFactory.Create(log)
                : DissectorPipelineFactory.Create(log, fallback);
        });
        registry.AddSingleton<FlowTable>(ctx => new FlowTable(onEvicted: key => ctx.Get<SequenceAdjustmentTable>().ResetFlow(key)));
        registry.AddSingleton<CaptureSourceRegistry>(_ => new CaptureSourceRegistry(
            [new FileCaptureSourceFactory(), new PcapCaptureSourceFactory()]));
        registry.AddSingleton<INetworkInterfaceProvider>(_ => new PcapNetworkInterfaceProvider());
        registry.AddSingleton<IApplicationCatalog>(_ => new WindowsProcessCatalog());
        registry.AddSingleton<IConnectionOwnerProvider>(_ => new WindowsConnectionOwnerProvider());
        registry.AddSingleton<IEtwNetworkOwnerSource>(_ => new WindowsEtwNetworkOwnerSource());
    }

    private static void RegisterProxyAndRules(ComponentRegistry registry)
    {
        registry.AddSingleton<IProxyServer>(ctx => new HttpProxyServer(
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<ICertificateAuthority>(),
            ctx.Get<ProxySessionRecorder>(),
            ctx.Get<ExchangeBatchPump>(),
            ctx.Get<IRewriteEngine>(),
            ctx.Get<IRequestBlocker>(),
            ctx.Get<IWebHookDispatcher>(),
            ctx.Get<IAutomationGate>(),
            ctx.Get<IProxyRuleGate>(),
            ctx.Get<IBreakpointController>()));
        registry.AddSingleton<ProxySessionRecorder>(ctx => new ProxySessionRecorder(
            ctx.Get<ISessionStore>(),
            ctx.Get<PacketBufferPool>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<FlowTable>(),
            ctx.Get<ILogSink>()));
        // F74：交换提交成功后按批外发 netlens.webhook.exchange 事件回调（HTTPS 解密内 HTTP/2 事务同链路）。
        // F268：外发前经 WebHookRuleEngine 按面板规则表过滤（只回调命中启用规则的事务，规则为空时保持全量）。
        registry.AddSingleton<WebHookRuleEngine>(ctx => new WebHookRuleEngine(ctx.Get<IAutomationRuleStore>(), ctx.Get<ILogSink>()));
        registry.AddSingleton<ExchangeBatchPump>(ctx => new ExchangeBatchPump(
            new WebHookExchangeNotifier(ctx.Get<ProxySessionRecorder>(), ctx.Get<IWebHookDispatcher>(), rules: ctx.Get<WebHookRuleEngine>())));
        registry.AddSingleton<ICertificateAuthority>(_ => new CertificateAuthority());
        registry.AddSingleton<ISystemProxy>(_ => OperatingSystem.IsWindows()
            ? new WindowsSystemProxy()
            : new UnsupportedSystemProxy());
        registry.AddSingleton<IRuleStore>(_ => new InMemoryRuleStore());
        registry.AddSingleton<IRewriteEngine>(ctx => new RewriteEngine(ctx.Get<IRuleStore>(), ctx.Get<IClock>()));
        registry.AddSingleton<IRequestBlocker>(ctx => new RuleRequestBlocker(ctx.Get<IRuleStore>(), ctx.Get<IClock>()));
        registry.AddSingleton<IBreakpointController>(ctx => new BreakpointManager(log: ctx.Get<ILogSink>(), clock: ctx.Get<IClock>()));
        // F251 / F252：转发侧规则闸——规则面板的「拦截器」（breakpoint）与「重定向」（redirect）动作在代理转发前生效。
        registry.AddSingleton<IProxyRuleGate>(ctx => new ProxyRuleGate(ctx.Get<IRuleStore>()));
        registry.AddSingleton<IPacketSender>(ctx => new PacketSender(ctx.Get<IClock>()));
        // 本地服务面板（UI 规范 §26.4.15 / §26.4.18）：回环 HTTP API 与 MCP JSON-RPC 服务（仅本地、不联网）
        registry.AddSingleton<LocalApiService>(ctx => new LocalApiService(ctx.Get<IClock>()));
        registry.AddSingleton<McpServerService>(_ => new McpServerService());
        // 自动化面板（UI 规范 §26.4.16 / §26.4.17）：接管域互斥门、配额、WebHook / 转发器分发器与规则存储
        registry.AddSingleton<IAutomationGate>(_ => new AutomationGate());
        registry.AddSingleton<AutomationBudget>(ctx => new AutomationBudget(clock: ctx.Get<IClock>()));
        registry.AddSingleton<IWebHookDispatcher>(ctx => new WebHookDispatcher(
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IAutomationGate>(),
            ctx.Get<AutomationBudget>()));
        registry.AddSingleton<IForwarderDispatcher>(ctx => new ForwarderDispatcher(
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IAutomationGate>()));
        registry.AddSingleton<IAutomationRuleStore>(_ => new InMemoryAutomationRuleStore());
        registry.AddSingleton<SequenceAdjustmentTable>(_ => new SequenceAdjustmentTable());
        registry.AddSingleton<TcpSequenceCompensator>(ctx => new TcpSequenceCompensator(ctx.Get<SequenceAdjustmentTable>(), ctx.Get<IClock>()));
    }

    private static void RegisterServices(ComponentRegistry registry)
    {
        registry.AddSingleton<CaptureScopeController>(_ => new CaptureScopeController());
        registry.AddSingleton<ICaptureScopeController>(ctx => ctx.Get<CaptureScopeController>());
        registry.AddSingleton<CaptureService>(ctx => new CaptureService(
            ctx.Get<ISessionStore>(),
            ctx.Get<CaptureSourceRegistry>(),
            ctx.Get<PacketBufferPool>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<FlowTable>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<IApplicationCatalog>(),
            ctx.Get<IConnectionOwnerProvider>(),
            ctx.Get<IEtwNetworkOwnerSource>(),
            ctx.Get<CaptureScopeController>(),
            ctx.Get<IAppEventBus>()));
        registry.AddSingleton<TrafficQueryService>(ctx => new TrafficQueryService(ctx.Get<ISessionStore>(), ctx.Get<DissectorPipeline>()));
        registry.AddSingleton<SessionService>(ctx => new SessionService(
            ctx.Get<ISessionStore>(),
            ctx.Get<CaptureService>(),
            ctx.Get<IExporter>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<TrafficQueryService>()));
        registry.AddSingleton<PacketInspectionService>(ctx => new PacketInspectionService(ctx.Get<ISessionStore>(), ctx.Get<DissectorPipeline>()));
        registry.AddSingleton<PacketBinaryViewService>(ctx => new PacketBinaryViewService(ctx.Get<PacketInspectionService>()));
        registry.AddSingleton<FilterSearchService>(ctx => new FilterSearchService(
            ctx.Get<ISessionStore>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<ISearchIndex>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<ExportService>(ctx => new ExportService(ctx.Get<SessionService>(), ctx.Get<IClock>()));
        registry.AddSingleton<PayloadExportService>(ctx => new PayloadExportService(ctx.Get<PacketBinaryViewService>(), ctx.Get<FollowStreamService>(), ctx.Get<ILogSink>(), ctx.Get<IClock>()));
        registry.AddSingleton<FollowStreamService>(ctx => new FollowStreamService(ctx.Get<ISessionStore>(), ctx.Get<DissectorPipeline>()));
        registry.AddSingleton<ClassificationPipeline>(ctx => new ClassificationPipeline(
            ClassificationModule.CreateDefaultClassifiers(),
            ctx.Get<ILogSink>(),
            new ClassificationCache()));
        registry.AddSingleton<ColorRuleEngine>(ctx =>
        {
            var filters = ctx.Get<FilterSearchService>();
            return new ColorRuleEngine(DefaultColorRules.Create(), expression =>
            {
                var compiled = filters.Compile(expression);
                return compiled.IsSuccess ? compiled.Value : null;
            }, ctx.Get<ILogSink>());
        });
        registry.AddSingleton<ClassificationService>(ctx => new ClassificationService(
            ctx.Get<ISessionStore>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<ClassificationPipeline>(),
            ctx.Get<ColorRuleEngine>()));
        registry.AddSingleton<NetworkInterfaceService>(ctx => new NetworkInterfaceService(ctx.Get<INetworkInterfaceProvider>()));
        registry.AddSingleton<CodecService>(_ => new CodecService());
        registry.AddSingleton<ApplicationCatalogService>(ctx => new ApplicationCatalogService(ctx.Get<IApplicationCatalog>()));
        registry.AddSingleton<AppCaptureService>(ctx => new AppCaptureService(
            ctx.Get<ApplicationCatalogService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<ICaptureScopeController>(),
            ctx.Get<IAppEventBus>(),
            activeFilters: ctx.Get<CaptureScopeController>(),
            connectionOwners: ctx.Get<IConnectionOwnerProvider>(),
            etwOwners: ctx.Get<IEtwNetworkOwnerSource>()));
        registry.AddSingleton<StatisticsService>(ctx => new StatisticsService(ctx.Get<ISessionStore>()));
        registry.AddSingleton<PacketDataService>(ctx => new PacketDataService(ctx.Get<ISessionStore>(), ctx.Get<TrafficQueryService>(), ctx.Get<IClock>()));
        registry.AddSingleton<TrafficCorrelationService>(_ => new TrafficCorrelationService());
        registry.AddSingleton<DiagnosticsService>(ctx => new DiagnosticsService(ctx.Get<RingBufferLogSink>(), clock: ctx.Get<IClock>()));
        registry.AddSingleton<ProxyService>(ctx => new ProxyService(
            ctx.Get<IProxyServer>(),
            ctx.Get<ICertificateAuthority>(),
            ctx.Get<ISystemProxy>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<ProxySessionRecorder>(),
            ctx.Get<ExchangeBatchPump>()));
        registry.AddSingleton<RuleService>(ctx => new RuleService(ctx.Get<IRuleStore>(), ctx.Get<IBreakpointController>(), ctx.Get<IRewriteEngine>()));
        registry.AddSingleton<ReplayService>(ctx => new ReplayService(
            ctx.Get<IPacketSender>(),
            ctx.Get<ISessionStore>(),
            ctx.Get<PacketInspectionService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<IProxyServer>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<IReplayEngine>(ctx => ctx.Get<ReplayService>());
        registry.AddSingleton<IPackKnowledgeBase>(_ => new BuiltInKnowledgeBase());
        registry.AddSingleton<IPackTraitCatalog>(ctx => new PacketTraitCatalog(ctx.Get<ISessionStore>()));
        registry.AddSingleton<PackKnowledgeService>(ctx => new PackKnowledgeService(
            ctx.Get<IPackKnowledgeBase>(),
            ctx.Get<IPackTraitCatalog>(),
            ai: null,
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>()));
        registry.AddSingleton<PluginManager>(ctx => new PluginManager(
            Path.Combine(Path.GetDirectoryName(DefaultDatabasePath()) ?? AppContext.BaseDirectory, "plugins"),
            log: ctx.Get<ILogSink>(),
            clock: ctx.Get<IClock>()));
        registry.AddSingleton<PluginService>(ctx => new PluginService(ctx.Get<PluginManager>()));
        registry.AddSingleton<PacketFormatRegistry>(_ => new PacketFormatRegistry());
        registry.AddSingleton<IPacketFormatHub>(ctx => new PluginFormatHub(ctx.Get<PacketFormatRegistry>(), ctx.Get<PluginManager>()));
        registry.AddSingleton<PacketAnalyzerRegistry>(ctx => new PacketAnalyzerRegistry(ctx.Get<PluginManager>()));
        registry.AddSingleton<IPacketAnalyzerRegistry>(ctx => ctx.Get<PacketAnalyzerRegistry>());

        // 设备桥（M11）：移动配对邀请、证书门户、ADB 代理与统一设备注册表；UI「设备配对」卡片按需生成二维码。
        registry.AddSingleton<DevicePairingService>(ctx => new DevicePairingService(ctx.Get<IClock>()));
        registry.AddSingleton<IDevicePairing>(ctx => ctx.Get<DevicePairingService>());
        registry.AddSingleton<CertificatePortalService>(ctx => new CertificatePortalService(ctx.Get<IClock>()));
        registry.AddSingleton<DeviceRegistryService>(_ => new DeviceRegistryService());
        registry.AddSingleton<AdbDeviceManager>(ctx => new AdbDeviceManager(new AdbClient(), ctx.Get<ILogSink>()));
        registry.AddSingleton<DeviceService>(ctx => new DeviceService(
            ctx.Get<IDevicePairing>(),
            ctx.Get<CertificatePortalService>(),
            ctx.Get<AdbDeviceManager>(),
            ctx.Get<DeviceRegistryService>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
    }

    private static void RegisterSchedulingAndUpdate(ComponentRegistry registry, string databasePath)
    {
        registry.AddSingleton<IFaultReporter>(_ => new InMemoryFaultReporter());
        registry.AddSingleton<IComponentHostRegistry>(_ => new InMemoryComponentHostRegistry());
        registry.AddSingleton<IWorkScheduler>(ctx => new WorkScheduler(log: ctx.Get<ILogSink>(), clock: ctx.Get<IClock>()));
        registry.AddSingleton<IMemoryGovernor>(ctx => new MemoryGovernor(log: ctx.Get<ILogSink>(), clock: ctx.Get<IClock>()));
        registry.AddSingleton<IProcessSupervisor>(ctx => new ProcessSupervisor(log: ctx.Get<ILogSink>(), clock: ctx.Get<IClock>()));
        registry.AddSingleton<InMemoryModuleRegistry>(ctx => new InMemoryModuleRegistry(
        [
            new CaptureModule(),
            new ClassificationModule(),
            new DissectionModule(),
            new FilteringModule(),
            new FlowsModule(),
            new StorageModule(),
            new ProxyModule(),
            new RulesModule(),
            new RealtimeModule(),
            new UpdateModule(),
            new WeChatModule(),
            new AiModule(),
            new AutomationModule(),
        ], ctx.Get<ILogSink>()));
        registry.AddSingleton<IModuleRegistry>(ctx => ctx.Get<InMemoryModuleRegistry>());
        var stateDirectory = UpdateStateDirectory(databasePath);
        registry.AddSingleton<IUpdateStateStore>(ctx => new FileUpdateStateStore(stateDirectory, ctx.Get<IClock>()));
        registry.AddSingleton<IInstalledManifestStore>(ctx => new FileInstalledManifestStore(stateDirectory, ctx.Get<IClock>()));
        registry.AddSingleton<IUpdatePlanner>(ctx => new BasicUpdatePlanner(ctx.Get<IClock>()));
        registry.AddSingleton<IUpdateSafetyEvaluator>(_ => new EnvironmentUpdateSafetyEvaluator());
        registry.AddSingleton<IReleaseFeed>(_ => new UnsupportedReleaseFeed());
        registry.AddSingleton<IUpdateDownloader>(_ => new FileUpdateDownloader());
        registry.AddSingleton<IUpdateManifestVerifier>(_ => new FileUpdateManifestVerifier());
        registry.AddSingleton<IUpdatePackageReader>(_ => new FileUpdatePackageReader());
        registry.AddSingleton<IUpdateStager>(_ => new UnsupportedUpdateStager());
        registry.AddSingleton<IUpdateApplier>(ctx => new UnsupportedUpdateApplier(ctx.Get<IClock>()));
        registry.AddSingleton<IUpdaterLauncher>(_ => new UnsupportedUpdaterLauncher());
        registry.AddSingleton<IRollbackManager>(ctx => new InMemoryRollbackManager(ctx.Get<IClock>()));
        registry.AddSingleton<ISecretStore>(_ => new InMemorySecretStore());
        registry.AddSingleton<AiCircuitBreaker>(ctx => new AiCircuitBreaker(clock: ctx.Get<IClock>()));
        registry.AddSingleton<AiProviderSettingsService>(ctx => new AiProviderSettingsService(
            AiProviderSettingsPath(databasePath),
            ctx.Get<ISecretStore>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            breaker: ctx.Get<AiCircuitBreaker>()));
        registry.AddSingleton<AiToolRegistry>(ctx =>
        {
            var tools = new AiToolRegistry();
            AiToolCatalog.RegisterDefaults(tools, ctx.Get<TrafficQueryService>(), ctx.Get<FollowStreamService>(), ctx.Get<ISessionStore>());
            return tools;
        });
        registry.AddSingleton<AssistantEngine>(ctx => new AssistantEngine(ctx.Get<AiProviderSettingsService>()));
        registry.AddSingleton<AiConversationStore>(_ => new AiConversationStore());
        registry.AddSingleton<AiService>(ctx => new AiService(
            ctx.Get<AssistantEngine>(),
            providers: ctx.Get<AiProviderSettingsService>(),
            tools: ctx.Get<AiToolRegistry>(),
            conversations: ctx.Get<AiConversationStore>(),
            sessions: ctx.Get<ISessionStore>(),
            clock: ctx.Get<IClock>()));
        registry.AddSingleton<ContextMenuService>(ctx => new ContextMenuService(
            [
                new PacketContextMenuProvider(),
                new PayloadSelectionContextMenuProvider(),
                new AppContextMenuProvider(),
                new ExchangeContextMenuProvider(),
                new TlsToolsContextMenuProvider(),
            ],
            loadedModulesAccessor: () => ctx.Get<IModuleRegistry>().Loaded,
            log: ctx.Get<ILogSink>(),
            clock: ctx.Get<IClock>()));
        registry.AddSingleton<InsightFeedbackStore>(_ => new InsightFeedbackStore());
        registry.AddSingleton<PacketAnalysisService>(ctx => new PacketAnalysisService(
            engine: new InsightEngine(
                ctx.Get<TrafficQueryService>(),
                clock: ctx.Get<IClock>(),
                synthesizer: new LlmInsightSynthesizer(ctx.Get<AiProviderSettingsService>(), ctx.Get<IClock>()),
                feedback: ctx.Get<InsightFeedbackStore>()),
            lineage: ctx.Get<ILineageStore>(),
            bus: ctx.Get<IAppEventBus>(),
            log: ctx.Get<ILogSink>(),
            clock: ctx.Get<IClock>(),
            store: ctx.Get<ISessionStore>(),
            feedback: ctx.Get<InsightFeedbackStore>()));
        registry.AddSingleton<AutomationService>(ctx => new AutomationService(
            ctx.Get<IAutomationGate>(),
            ctx.Get<IWebHookDispatcher>(),
            ctx.Get<IForwarderDispatcher>(),
            ctx.Get<IAutomationRuleStore>(),
            ctx.Get<ILogSink>(),
            AutomationSettingsPath(databasePath)));
        registry.AddSingleton<ComposerService>(ctx => new ComposerService(
            ctx.Get<IPacketSender>(),
            ctx.Get<IClock>(),
            ComposerSchemesPath(databasePath)));
        registry.AddSingleton<IHotSwapCoordinator>(ctx => new BasicHotSwapCoordinator(
            ctx.Get<IComponentHostRegistry>(),
            ctx.Get<IModuleRegistry>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<IRealtimeSessionStore>(ctx => new InMemoryRealtimeSessionStore(ctx.Get<IClock>()));
        registry.AddSingleton<ISrtpKeyProvider>(_ => new InMemorySrtpKeyProvider());
        registry.AddSingleton<RuntimeSchedulerService>(ctx => new RuntimeSchedulerService(
            ctx.Get<IWorkScheduler>(),
            ctx.Get<IMemoryGovernor>(),
            ctx.Get<IProcessSupervisor>(),
            ctx.Get<IModuleRegistry>(),
            ctx.Get<IFaultReporter>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<RealtimeService>(ctx => new RealtimeService(
            ctx.Get<ISrtpKeyProvider>(),
            ctx.Get<IRealtimeSessionStore>(),
            ctx.Get<IEventBus>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>()));
        registry.AddSingleton<UpdateService>(ctx => new UpdateService(
            ctx.Get<IReleaseFeed>(),
            ctx.Get<IUpdateDownloader>(),
            ctx.Get<IUpdatePackageReader>(),
            ctx.Get<IUpdateManifestVerifier>(),
            ctx.Get<IUpdatePlanner>(),
            ctx.Get<IUpdateSafetyEvaluator>(),
            ctx.Get<IUpdateStager>(),
            ctx.Get<IUpdateApplier>(),
            ctx.Get<IUpdaterLauncher>(),
            ctx.Get<IRollbackManager>(),
            ctx.Get<IUpdateStateStore>(),
            ctx.Get<IInstalledManifestStore>(),
            ctx.Get<ISecretStore>(),
            ctx.Get<IWorkScheduler>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>(),
            ctx.Get<IModuleRegistry>()));
        registry.AddSingleton<HotSwapService>(ctx => new HotSwapService(
            ctx.Get<IHotSwapCoordinator>(),
            ctx.Get<IComponentHostRegistry>(),
            ctx.Get<IModuleRegistry>(),
            ctx.Get<IUpdateStateStore>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>()));
        registry.AddSingleton<ILineageStore>(ctx => new InMemoryLineageStore(ctx.Get<IClock>()));
        registry.AddSingleton<IRawInterceptController>(_ => new InMemoryRawInterceptController());
        registry.AddSingleton<ILineageMatcher>(_ => new RecaptureMatcher());
        registry.AddSingleton<IModificationEngine>(ctx => new ModificationEngine(
            ctx.Get<IRawInterceptController>(),
            ctx.Get<IPacketSender>(),
            ctx.Get<IClock>(),
            breakpoints: ctx.Get<IBreakpointController>(),
            rewrite: ctx.Get<IRewriteEngine>(),
            replay: ctx.Get<IReplayEngine>(),
            sequences: ctx.Get<SequenceAdjustmentTable>()));
        registry.AddSingleton<RecaptureCorrelationService>(ctx => new RecaptureCorrelationService(
            ctx.Get<ILineageMatcher>(),
            ctx.Get<ILineageStore>(),
            ctx.Get<ISessionStore>(),
            ctx.Get<IEventBus>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>()));
        registry.AddSingleton<ModificationService>(ctx => new ModificationService(
            ctx.Get<IModificationEngine>(),
            ctx.Get<IRawInterceptController>(),
            ctx.Get<ILineageStore>(),
            ctx.Get<RecaptureCorrelationService>(),
            ctx.Get<ISessionStore>(),
            ctx.Get<IEventBus>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>(),
            ctx.Get<IBreakpointController>()));
        registry.AddSingleton<LineageService>(ctx => new LineageService(
            ctx.Get<ILineageStore>(),
            ctx.Get<IEventBus>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IFaultReporter>()));
    }

    private static string UpdateStateDirectory(string databasePath)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        return Path.Combine(string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root, "updates");
    }

    private static void RegisterUseCases(ComponentRegistry registry)
    {
        registry.AddSingleton<UseCaseRunner>(ctx => new UseCaseRunner(ctx.Get<ILogSink>(), ctx.Get<IClock>()));
        registry.AddSingleton<ListSessionsUseCase>(ctx => new ListSessionsUseCase(ctx.Get<SessionService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ImportCaptureFileUseCase>(ctx => new ImportCaptureFileUseCase(ctx.Get<SessionService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<QueryPacketsUseCase>(ctx => new QueryPacketsUseCase(ctx.Get<TrafficQueryService>(), ctx.Get<UseCaseRunner>(), ctx.Get<FilterSearchService>()));
        registry.AddSingleton<GetPacketDetailUseCase>(ctx => new GetPacketDetailUseCase(ctx.Get<PacketInspectionService>(), ctx.Get<UseCaseRunner>(), ctx.Get<ClassificationService>()));
        registry.AddSingleton<SearchTrafficUseCase>(ctx => new SearchTrafficUseCase(ctx.Get<FilterSearchService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ExportSessionUseCase>(ctx => new ExportSessionUseCase(ctx.Get<ExportService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ExportPayloadUseCase>(ctx => new ExportPayloadUseCase(ctx.Get<PayloadExportService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListFlowsUseCase>(ctx => new ListFlowsUseCase(ctx.Get<FollowStreamService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<FollowFlowUseCase>(ctx => new FollowFlowUseCase(ctx.Get<FollowStreamService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListNetworkInterfacesUseCase>(ctx => new ListNetworkInterfacesUseCase(ctx.Get<NetworkInterfaceService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListRunningAppsUseCase>(ctx => new ListRunningAppsUseCase(ctx.Get<ApplicationCatalogService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListCapturableAppsUseCase>(ctx => new ListCapturableAppsUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetAppCaptureSummaryUseCase>(ctx => new GetAppCaptureSummaryUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetAttributionDiagnosticsUseCase>(ctx => new GetAttributionDiagnosticsUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<UpdateCaptureTargetsUseCase>(ctx => new UpdateCaptureTargetsUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<UpdateCaptureInterfacesUseCase>(ctx => new UpdateCaptureInterfacesUseCase(ctx.Get<CaptureService>(), ctx.Get<NetworkInterfaceService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<StartCaptureUseCase>(ctx => new StartCaptureUseCase(
            ctx.Get<CaptureService>(),
            ctx.Get<SessionService>(),
            ctx.Get<NetworkInterfaceService>(),
            ctx.Get<UseCaseRunner>(),
            ctx.Get<ApplicationCatalogService>(),
            ctx.Get<ProxyService>(),
            ctx.Get<AppCaptureService>()));
        registry.AddSingleton<EnsureCertificateUseCase>(ctx => new EnsureCertificateUseCase(ctx.Get<ProxyService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListProtocolToolsUseCase>(ctx => new ListProtocolToolsUseCase(ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<RunProtocolToolUseCase>(ctx => new RunProtocolToolUseCase(ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListDecodersUseCase>(ctx => new ListDecodersUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<CodecService>()));
        registry.AddSingleton<RunDecoderUseCase>(ctx => new RunDecoderUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<CodecService>()));
        registry.AddSingleton<GetPacketHexUseCase>(ctx => new GetPacketHexUseCase(ctx.Get<PacketInspectionService>(), ctx.Get<UseCaseRunner>(), ctx.Get<PacketBinaryViewService>()));
        registry.AddSingleton<PacketNoteService>(ctx => new PacketNoteService(
            ctx.Get<INoteStore>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<IAppEventBus>()));
        registry.AddSingleton<ManagePacketNotesUseCase>(ctx => new ManagePacketNotesUseCase(ctx.Get<PacketNoteService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<PacketBookmarkService>(ctx => new PacketBookmarkService(
            ctx.Get<IBookmarkStore>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<ManagePacketBookmarksUseCase>(ctx => new ManagePacketBookmarksUseCase(ctx.Get<PacketBookmarkService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageProvidersUseCase>(ctx => new ManageProvidersUseCase(ctx.Get<AiProviderSettingsService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageSenderSchemesUseCase>(ctx => new ManageSenderSchemesUseCase(ctx.Get<ComposerService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<SendPacketsUseCase>(ctx => new SendPacketsUseCase(ctx.Get<ComposerService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ComparePacketsUseCase>(ctx => new ComparePacketsUseCase(ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageInterceptRulesUseCase>(ctx => new ManageInterceptRulesUseCase(ctx.Get<RuleService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageModifierRulesUseCase>(ctx => new ManageModifierRulesUseCase(ctx.Get<RuleService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageResponderRulesUseCase>(ctx => new ManageResponderRulesUseCase(ctx.Get<RuleService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageRedirectRulesUseCase>(ctx => new ManageRedirectRulesUseCase(ctx.Get<RuleService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManageValueLibraryUseCase>(ctx => new ManageValueLibraryUseCase(ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetTrafficStatsUseCase>(ctx => new GetTrafficStatsUseCase(ctx.Get<StatisticsService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ControlLocalServiceUseCase>(ctx => new ControlLocalServiceUseCase(ctx.Get<LocalApiService>(), ctx.Get<McpServerService>(), ctx.Get<ProxyService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<IToolboxCatalog>(_ => new ModuleToolboxCatalog());
        registry.AddSingleton<IToolInvoker>(_ => new ModuleToolInvoker());
        registry.AddSingleton<RunToolUseCase>(ctx => new RunToolUseCase(ctx.Get<IToolInvoker>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<QueryPacketKnowledgeUseCase>(ctx => new QueryPacketKnowledgeUseCase(ctx.Get<PackKnowledgeService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ManagePluginsUseCase>(ctx => new ManagePluginsUseCase(ctx.Get<PluginService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<AnalyzeTrafficUseCase>(ctx => new AnalyzeTrafficUseCase(ctx.Get<PacketAnalysisService>(), ctx.Get<FilterSearchService>(), ctx.Get<UseCaseRunner>(), ctx.Get<IAppEventBus>()));
        registry.AddSingleton<ShowContextMenuUseCase>(ctx => new ShowContextMenuUseCase(ctx.Get<ContextMenuService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<AiAssistUseCase>(ctx => new AiAssistUseCase(ctx.Get<AiService>(), ctx.Get<UseCaseRunner>()));
    }

    /// <summary>微信与小程序（M23）：合规门禁、包门面服务与用例；数据根目录为会话库同目录下 <c>data/wechat</c>。</summary>
    private static void RegisterWeChat(ComponentRegistry registry, string databasePath)
    {
        var dataRoot = WeChatDataDirectory.ForDatabase(databasePath);
        registry.AddSingleton<IWeChatComplianceGate>(_ => new FileWeChatComplianceGate(dataRoot));
        registry.AddSingleton<MiniProgramPackageService>(ctx => new MiniProgramPackageService(dataRoot, gate: ctx.Get<IWeChatComplianceGate>()));
        registry.AddSingleton<ImportMiniProgramPackageUseCase>(ctx => new ImportMiniProgramPackageUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<UnpackMiniProgramPackageUseCase>(ctx => new UnpackMiniProgramPackageUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<ListMiniProgramPackagesUseCase>(ctx => new ListMiniProgramPackagesUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<DeleteMiniProgramPackageUseCase>(ctx => new DeleteMiniProgramPackageUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<ListMiniProgramFilesUseCase>(ctx => new ListMiniProgramFilesUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<ReadMiniProgramFileUseCase>(ctx => new ReadMiniProgramFileUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<ReadDecodedMiniProgramFileUseCase>(ctx => new ReadDecodedMiniProgramFileUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<MiniProgramInspector>(ctx => new MiniProgramInspector(ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<ScanMiniProgramRisksUseCase>(ctx => new ScanMiniProgramRisksUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramInspector>()));
        registry.AddSingleton<ApplyMiniProgramRetentionUseCase>(ctx => new ApplyMiniProgramRetentionUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramPackageService>()));
        registry.AddSingleton<MiniProgramSourceService>(_ => new MiniProgramSourceService());
        registry.AddSingleton<DiscoverMiniProgramSourcesUseCase>(ctx => new DiscoverMiniProgramSourcesUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramSourceService>()));
        registry.AddSingleton<MiniProgramTrafficService>(ctx => new MiniProgramTrafficService(ctx.Get<TrafficQueryService>(), ctx.Get<ISessionStore>()));
        registry.AddSingleton<FindMiniProgramTrafficUseCase>(ctx => new FindMiniProgramTrafficUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<MiniProgramTrafficService>()));
        registry.AddSingleton<ManageWeChatConsentUseCase>(ctx => new ManageWeChatConsentUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<IWeChatComplianceGate>()));
    }

    private static void RegisterViewModels(ComponentRegistry registry)
    {
        // UI 领域界面服务（UI 规范 §26.5）：工具箱/解码器/展示投影；统计与比对按页实例化（无状态或页内历史）
        registry.AddSingleton<ToolboxService>(ctx => new ToolboxService(ctx.Get<ListProtocolToolsUseCase>(), ctx.Get<RunProtocolToolUseCase>()));
        registry.AddSingleton<DecoderCatalogService>(ctx => new DecoderCatalogService(ctx.Get<ListDecodersUseCase>(), ctx.Get<RunDecoderUseCase>()));
        registry.AddSingleton<PacketPresentationService>(_ => new PacketPresentationService());
        registry.AddSingleton<MainViewModel>(ctx => new MainViewModel(
            ctx.Get<ListSessionsUseCase>(),
            ctx.Get<ImportCaptureFileUseCase>(),
            ctx.Get<QueryPacketsUseCase>(),
            ctx.Get<GetPacketDetailUseCase>(),
            ctx.Get<SearchTrafficUseCase>(),
            ctx.Get<ExportSessionUseCase>(),
            ctx.Get<GetPacketHexUseCase>(),
            ctx.Get<ManagePacketNotesUseCase>(),
            ctx.Get<IAppEventBus>(),
            ctx.Get<PacketPresentationService>(),
            ctx.Get<ExportPayloadUseCase>()));
        registry.AddSingleton<CaptureViewModel>(ctx => new CaptureViewModel(
            ctx.Get<ListNetworkInterfacesUseCase>(),
            ctx.Get<ListRunningAppsUseCase>(),
            ctx.Get<ListSessionsUseCase>(),
            ctx.Get<StartCaptureUseCase>(),
            ctx.Get<QueryPacketsUseCase>(),
            ctx.Get<GetPacketDetailUseCase>(),
            ctx.Get<GetPacketHexUseCase>(),
            ctx.Get<ManagePacketNotesUseCase>(),
            ctx.Get<IAppEventBus>(),
            ctx.Get<PacketPresentationService>(),
            ctx.Get<EnsureCertificateUseCase>(),
            ctx.Get<GetAppCaptureSummaryUseCase>(),
            ctx.Get<UpdateCaptureTargetsUseCase>(),
            ctx.Get<UpdateCaptureInterfacesUseCase>()));
        registry.AddSingleton<ToolboxViewModel>(ctx => new ToolboxViewModel(
            ctx.Get<ToolboxService>(),
            ctx.Get<GetPacketHexUseCase>()));
        registry.AddSingleton<FollowStreamViewModel>(ctx => new FollowStreamViewModel(
            ctx.Get<ListFlowsUseCase>(),
            ctx.Get<FollowFlowUseCase>()));
        registry.AddSingleton<PanelWorkbenchViewModel>(ctx => new PanelWorkbenchViewModel(
            ctx.Get<IWorkspacePanelRegistry>(),
            ctx.Get<WorkspaceLayoutService>(),
            ctx.Get<RingBufferLogSink>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<DiagnosticsService>(),
            ctx.Get<RuleService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<IPacketSender>(),
            ctx.Get<ReplayService>(),
            ctx.Get<LocalApiService>(),
            ctx.Get<McpServerService>(),
            ctx.Get<UpdateService>(),
            ctx.Get<HotSwapService>(),
            ctx.Get<AiProviderSettingsService>(),
            ctx.Get<AutomationService>(),
            ctx.Get<ComposerService>(),
            ctx.Get<ManageSenderSchemesUseCase>(),
            ctx.Get<QueryPacketKnowledgeUseCase>(),
            ctx.Get<AnalyzeTrafficUseCase>(),
            ctx.Get<AiAssistUseCase>(),
            ctx.Get<IAppEventBus>()));
        registry.AddSingleton<PluginCenterViewModel>(ctx => new PluginCenterViewModel(ctx.Get<ManagePluginsUseCase>()));
        registry.AddSingleton<DecoderViewModel>(ctx => new DecoderViewModel(ctx.Get<DecoderCatalogService>()));
        registry.AddSingleton<WeChatViewModel>(ctx => new WeChatViewModel(
            ctx.Get<ManageWeChatConsentUseCase>(),
            ctx.Get<ListMiniProgramPackagesUseCase>(),
            ctx.Get<ImportMiniProgramPackageUseCase>(),
            ctx.Get<UnpackMiniProgramPackageUseCase>(),
            ctx.Get<DeleteMiniProgramPackageUseCase>(),
            ctx.Get<ListMiniProgramFilesUseCase>(),
            ctx.Get<ReadMiniProgramFileUseCase>(),
            ctx.Get<ReadDecodedMiniProgramFileUseCase>(),
            ctx.Get<ScanMiniProgramRisksUseCase>(),
            ctx.Get<ApplyMiniProgramRetentionUseCase>(),
            ctx.Get<DiscoverMiniProgramSourcesUseCase>(),
            ctx.Get<FindMiniProgramTrafficUseCase>()));
        registry.AddSingleton<AppPickerViewModel>(ctx => new AppPickerViewModel(ctx.Get<ListCapturableAppsUseCase>()));
        registry.AddSingleton<CaptureTargetsBarViewModel>(ctx => new CaptureTargetsBarViewModel(
            ctx.Get<UpdateCaptureTargetsUseCase>(),
            ctx.Get<GetAppCaptureSummaryUseCase>(),
            ctx.Get<IAppEventBus>(),
            capturableApps: ctx.Get<ListCapturableAppsUseCase>()));
        registry.AddSingleton<AttributionDiagnosticsViewModel>(ctx => new AttributionDiagnosticsViewModel(
            ctx.Get<GetAttributionDiagnosticsUseCase>(),
            ctx.Get<DiagnosticsService>(),
            ctx.Get<IAppEventBus>()));
        registry.AddSingleton<ShellViewModel>(ctx => new ShellViewModel(
            ctx.Get<CaptureViewModel>(),
            ctx.Get<MainViewModel>(),
            ctx.Get<ToolboxViewModel>(),
            ctx.Get<FollowStreamViewModel>(),
            ctx.Get<PanelWorkbenchViewModel>(),
            ctx.Get<DecoderViewModel>(),
            ctx.Get<WeChatViewModel>(),
            ctx.Get<CaptureTargetsBarViewModel>(),
            ctx.Get<AppPickerViewModel>(),
            ctx.Get<AttributionDiagnosticsViewModel>(),
            ctx.Get<PluginCenterViewModel>()));
    }

    /// <summary>
    /// 工作区面板注册表与布局状态（UI 规范 §26.3）：显式注册 20 个面板（W1），
    /// 布局落盘到会话库同目录的 <c>config/workspace.json</c>（去抖 500 ms、原子写，坏文件回退默认并记 <c>WKS-2001</c>）。
    /// </summary>
    private static void RegisterWorkspace(ComponentRegistry registry, string databasePath)
    {
        registry.AddSingleton<IWorkspacePanelRegistry>(_ => WorkspacePanelCatalog.CreateRegistry());
        registry.AddSingleton<IWorkspacePanelStateStore>(ctx => new JsonWorkspacePanelStateStore(
            WorkspaceLayoutPath(databasePath),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<WorkspaceLayoutService>(ctx => new WorkspaceLayoutService(
            ctx.Get<IWorkspacePanelStateStore>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
    }

    /// <summary>AI Provider 设置文件路径：会话库同目录下 <c>config/ai-providers.json</c>。</summary>
    /// <param name="databasePath">SQLite 会话库路径。</param>
    public static string AiProviderSettingsPath(string databasePath)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        return Path.Combine(string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root, "config", "ai-providers.json");
    }

    /// <summary>发送方案持久化路径：会话库同目录下 <c>config/composer-schemes.json</c>。</summary>
    /// <param name="databasePath">SQLite 会话库路径。</param>
    public static string ComposerSchemesPath(string databasePath)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        return Path.Combine(string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root, "config", "composer-schemes.json");
    }

    /// <summary>自动化配置文件路径：会话库同目录下 <c>config/automation.json</c>。</summary>
    /// <param name="databasePath">SQLite 会话库路径。</param>
    public static string AutomationSettingsPath(string databasePath)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        return Path.Combine(string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root, "config", "automation.json");
    }

    /// <summary>布局文件路径：会话库同目录下 <c>config/workspace.json</c>。</summary>
    /// <param name="databasePath">SQLite 会话库路径。</param>
    public static string WorkspaceLayoutPath(string databasePath)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        return Path.Combine(string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root, "config", "workspace.json");
    }

    /// <summary>13 个界面服务与聚合快照（UI 规范 §30.3/§30.4）：显式装配，无反射与容器定位。</summary>
    private static void RegisterUiServices(ComponentRegistry registry)
    {
        registry.AddSingleton<IUiDispatcher>(_ => new AvaloniaUiDispatcher());
        registry.AddSingleton<INavigationService>(ctx => new ShellNavigationService(ctx.Get<ShellViewModel>()));
        registry.AddSingleton<IDialogService>(ctx => new DialogService(ctx.Get<IUiDispatcher>()));
        registry.AddSingleton<INotificationService>(ctx => new NotificationService(ctx.Get<IUiDispatcher>()));
        registry.AddSingleton<IShellBusyService>(_ => new ShellBusyService());
        registry.AddSingleton<IThemeService>(_ => new ThemeService());
        registry.AddSingleton<IPanelService>(ctx => new PanelService(ctx.Get<WorkspaceLayoutService>(), ctx.Get<IWorkspacePanelRegistry>()));
        registry.AddSingleton<IClipboardService>(_ => new ClipboardService());
        registry.AddSingleton<IFilePickerService>(_ => new FilePickerService());
        registry.AddSingleton<IShortcutService>(_ => new ShortcutService());
        registry.AddSingleton<ILocalizationService>(_ => new LocalizationService());
        registry.AddSingleton<IOverlayService>(_ => new OverlayService());
        registry.AddSingleton<IUiErrorPresenter>(ctx => new UiErrorPresenter(ctx.Get<INotificationService>()));
        // 改包 / 封包 / 回抓验证界面服务（F129）：收敛改包服务、原帧读取、发送器、查询与回抓关联
        registry.AddSingleton<PacketModifyService>(ctx => new PacketModifyService(
            ctx.Get<ModificationService>(),
            ctx.Get<GetPacketHexUseCase>(),
            ctx.Get<ComposerService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<RecaptureCorrelationService>(),
            ctx.Get<ILineageStore>(),
            ctx.Get<ISessionStore>()));
        registry.AddSingleton<UiServices>(ctx => new UiServices(
            ctx.Get<IUiDispatcher>(),
            ctx.Get<INavigationService>(),
            ctx.Get<IDialogService>(),
            ctx.Get<INotificationService>(),
            ctx.Get<IShellBusyService>(),
            ctx.Get<IThemeService>(),
            ctx.Get<IPanelService>(),
            ctx.Get<IClipboardService>(),
            ctx.Get<IFilePickerService>(),
            ctx.Get<IShortcutService>(),
            ctx.Get<ILocalizationService>(),
            ctx.Get<IOverlayService>(),
            ctx.Get<IUiErrorPresenter>(),
            ctx.Get<PacketModifyService>(),
            ctx.Get<ShowContextMenuUseCase>(),
            ctx.Get<ManagePacketBookmarksUseCase>()));
        // 外壳 MVVM（UI 规范 §30.9）：命令服务 / 窗口级服务 / 视图模型，视图只负责绑定
        registry.AddSingleton<IAppPickerDialogService>(ctx => new AppPickerDialogService(ctx.Get<ShellViewModel>()));
        registry.AddSingleton<IShellWindowService>(ctx => new ShellWindowService(
            ctx.Get<ShellViewModel>(),
            ctx.Get<IClipboardService>(),
            ctx.Get<INotificationService>(),
            ctx.Get<PacketModifyService>()));
        registry.AddSingleton<ICommandRecentStore>(_ => new JsonCommandRecentStore());
        registry.AddSingleton<ShellCommandService>(ctx => new ShellCommandService(
            ctx.Get<ShellViewModel>(),
            ctx.Get<UiServices>(),
            ctx.Get<IAppPickerDialogService>(),
            ctx.Get<IShellWindowService>()));
        registry.AddSingleton<CaptureWorkbenchViewModel>(ctx => new CaptureWorkbenchViewModel(
            ctx.Get<CaptureViewModel>(),
            ctx.Get<IUiDispatcher>()));
        registry.AddSingleton<WorkbenchViewModels>(ctx => new WorkbenchViewModels(
            new TxnWorkbenchViewModel(
                "app",
                ctx.Get<CaptureViewModel>(),
                ctx.Get<MainViewModel>(),
                ctx.Get<IUiDispatcher>(),
                ctx.Get<IPanelService>()),
            new TxnWorkbenchViewModel(
                "web",
                ctx.Get<CaptureViewModel>(),
                ctx.Get<MainViewModel>(),
                ctx.Get<IUiDispatcher>(),
                ctx.Get<IPanelService>())));
        registry.AddSingleton<ShellChromeViewModel>(ctx => new ShellChromeViewModel(
            ctx.Get<ShellViewModel>(),
            ctx.Get<UiServices>(),
            ctx.Get<ShellCommandService>(),
            ctx.Get<CaptureWorkbenchViewModel>(),
            ctx.Get<WorkbenchViewModels>().App,
            ctx.Get<WorkbenchViewModels>().Web,
            ctx.Get<ICommandRecentStore>()));
    }
}
