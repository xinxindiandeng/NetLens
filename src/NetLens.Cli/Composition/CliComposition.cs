namespace NetLens.Cli.Composition;

using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Cli.Logging;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Diagnostics;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Scheduling;
using NetLens.Kernel.WeChat;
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
using NetLens.Modules.TShark;
using NetLens.Modules.Update;
using NetLens.Modules.Knowledge;
using NetLens.Modules.WeChat;
using NetLens.Services.Applications;
using NetLens.Services.Binary;
using NetLens.Services.Capture;
using NetLens.Services.Classification;
using NetLens.Services.Exporting;
using NetLens.Services.Filtering;
using NetLens.Services.Knowledge;
using NetLens.Services.Follow;
using NetLens.Services.Lineage;
using NetLens.Services.Modification;
using NetLens.Services.Proxy;
using NetLens.Services.Query;
using NetLens.Services.Realtime;
using NetLens.Services.Recapture;
using NetLens.Services.Replay;
using NetLens.Services.Rules;
using NetLens.Services.Scheduling;
using NetLens.Services.Session;
using NetLens.Services.Update;
using NetLens.Services.WeChat;

/// <summary>CLI 组合根：显式工厂装配全部单例（无反射），并声明宿主形态。</summary>
public static class CliComposition
{
    /// <summary>默认数据库路径：<c>%LOCALAPPDATA%/NetLens/netlens.db</c>（可用环境变量 <c>NETLENS_DB</c> 或 <c>--db</c> 覆盖）。</summary>
    public static string DefaultDatabasePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "NetLens", "netlens.db");
    }

    /// <summary>构建组件图。</summary>
    /// <param name="databasePath">SQLite 会话库路径（空则按环境变量/默认目录解析）。</param>
    /// <param name="networkInterfaces">可注入替代的网络接口提供者（测试用，默认使用 Npcap 实现）。</param>
    /// <param name="applicationCatalog">可注入替代的运行中进程目录（测试用，默认使用 Windows Toolhelp32 实现）。</param>
    /// <param name="connectionOwners">可注入替代的系统连接表读取器（测试用，默认使用 Windows iphlpapi 实现）。</param>
    /// <param name="captureSourceFactories">可注入替代的抓包源工厂集合（测试用，默认离线文件 + Npcap 实时源）。</param>
    /// <param name="etwOwners">可注入替代的 ETW 归属事件源（测试用，默认 NT Kernel Logger 实时采集）。</param>
    /// <param name="tSharkFallback">可注入替代的未知协议兜底解析器（测试用；缺省检测本机 tshark，未找到则不注册兜底）。</param>
    public static ComponentGraph Build(
        string? databasePath = null,
        INetworkInterfaceProvider? networkInterfaces = null,
        IApplicationCatalog? applicationCatalog = null,
        IConnectionOwnerProvider? connectionOwners = null,
        IReadOnlyList<ICaptureSourceFactory>? captureSourceFactories = null,
        IEtwNetworkOwnerSource? etwOwners = null,
        IFallbackDissector? tSharkFallback = null)
    {
        RuntimeCapabilities.Current = HostProfile.Cli;
        var dbPath = ResolveDatabasePath(databasePath);
        var registry = new ComponentRegistry();

        RegisterInfrastructure(registry, dbPath);
        RegisterPipeline(registry, networkInterfaces, applicationCatalog, connectionOwners, captureSourceFactories, etwOwners, tSharkFallback);
        RegisterProxyAndRules(registry);
        RegisterServices(registry);
        RegisterSchedulingAndUpdate(registry, dbPath);
        RegisterUseCases(registry);
        RegisterWeChat(registry, dbPath);
        var graph = registry.Build();
        graph.Get<InMemoryModuleRegistry>().Attach(new ModuleContext(
            graph,
            graph.Get<IModuleRegistry>(),
            new Dictionary<string, object>(),
            graph.Get<ILogSink>(),
            graph.Get<IEventBus>(),
            HostProfile.Cli));
        return graph;
    }

    private static string ResolveDatabasePath(string? databasePath)
    {
        if (!string.IsNullOrWhiteSpace(databasePath))
        {
            return Path.GetFullPath(databasePath);
        }

        var fromEnvironment = Environment.GetEnvironmentVariable("NETLENS_DB");
        return string.IsNullOrWhiteSpace(fromEnvironment) ? DefaultDatabasePath() : Path.GetFullPath(fromEnvironment);
    }

    private static void RegisterInfrastructure(ComponentRegistry registry, string databasePath)
    {
        registry.AddSingleton<IClock>(SystemClock.Instance);
        // F90：统一经 LogPipeline（脱敏 → 采样 → 异常聚合 → 扇出），并落盘到库目录 logs/（轮转）。
        registry.AddSingleton<ILogSink>(_ => CreateLogSink(databasePath));
        registry.AddSingleton<IEventBus>(ctx => new TypedEventBus(log: ctx.Get<ILogSink>()));
        registry.AddSingleton<IAppEventBus>(ctx => new TypedAppEventBus(log: ctx.Get<ILogSink>()));
        registry.AddSingleton<PacketBufferPool>(_ => new PacketBufferPool());
        registry.AddSingleton<ISessionStore>(ctx => new SqliteSessionStore(databasePath, ctx.Get<PacketBufferPool>(), ctx.Get<IClock>()));
        registry.AddSingleton<IExporter>(ctx => new PcapngWriter(ctx.Get<ISessionStore>()));
        registry.AddSingleton<ISearchIndex>(_ => new Fts5SearchIndex(databasePath));
    }


    private static LogPipeline CreateLogSink(string databasePath)
    {
        var sinks = new List<ILogSink>
        {
            new ConsoleLogSink(LogLevel.Warn),
            new RingBufferLogSink(4096, LogLevel.Info),
        };
        var fileSink = TryCreateFileSink(databasePath);
        if (fileSink is not null)
        {
            sinks.Add(fileSink);
        }

        // 调试器附加时额外写 IDE 输出窗口（无文件 IO，便于断点期观察）。
        if (System.Diagnostics.Debugger.IsAttached)
        {
            sinks.Add(new DebugLogSink());
        }

        return new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Info, Async: false, Redact: true),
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
    private static void RegisterPipeline(
        ComponentRegistry registry,
        INetworkInterfaceProvider? networkInterfaces,
        IApplicationCatalog? applicationCatalog,
        IConnectionOwnerProvider? connectionOwners,
        IReadOnlyList<ICaptureSourceFactory>? captureSourceFactories,
        IEtwNetworkOwnerSource? etwOwners,
        IFallbackDissector? tSharkFallback)
    {
        registry.AddSingleton<DissectorPipeline>(ctx =>
        {
            var log = ctx.Get<ILogSink>();
            // 可选兜底：测试注入优先；否则检测本机 tshark，未找到时 TSharkModule.Fallback 为 null（纯内置解析，不阻断）。
            var fallback = tSharkFallback ?? new TSharkModule(log: log).Fallback;
            return fallback is null
                ? DissectorPipelineFactory.Create(log)
                : DissectorPipelineFactory.Create(log, fallback);
        });
        registry.AddSingleton<FlowTable>(ctx => new FlowTable(onEvicted: key => ctx.Get<SequenceAdjustmentTable>().ResetFlow(key)));
        registry.AddSingleton<CaptureSourceRegistry>(_ => new CaptureSourceRegistry(
            captureSourceFactories ?? [new FileCaptureSourceFactory(), new PcapCaptureSourceFactory()]));
        registry.AddSingleton<INetworkInterfaceProvider>(_ => networkInterfaces ?? new PcapNetworkInterfaceProvider());
        registry.AddSingleton<IApplicationCatalog>(_ => applicationCatalog ?? new WindowsProcessCatalog());
        registry.AddSingleton<IConnectionOwnerProvider>(_ => connectionOwners ?? new WindowsConnectionOwnerProvider());
        registry.AddSingleton<IEtwNetworkOwnerSource>(_ => etwOwners ?? new WindowsEtwNetworkOwnerSource());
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
            ruleGate: ctx.Get<IProxyRuleGate>(),
            breakpoints: ctx.Get<IBreakpointController>()));
        registry.AddSingleton<ProxySessionRecorder>(ctx => new ProxySessionRecorder(
            ctx.Get<ISessionStore>(),
            ctx.Get<PacketBufferPool>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<FlowTable>(),
            ctx.Get<ILogSink>()));
        registry.AddSingleton<ExchangeBatchPump>(ctx => new ExchangeBatchPump(ctx.Get<ProxySessionRecorder>()));
        registry.AddSingleton<ICertificateAuthority>(_ => new CertificateAuthority());
        registry.AddSingleton<ISystemProxy>(_ => OperatingSystem.IsWindows()
            ? new WindowsSystemProxy()
            : new UnsupportedSystemProxy());
        registry.AddSingleton<IRuleStore>(_ => new InMemoryRuleStore());
        registry.AddSingleton<IRewriteEngine>(ctx => new RewriteEngine(ctx.Get<IRuleStore>(), ctx.Get<IClock>()));
        registry.AddSingleton<IRequestBlocker>(ctx => new RuleRequestBlocker(ctx.Get<IRuleStore>(), ctx.Get<IClock>()));
        registry.AddSingleton<IBreakpointController>(ctx => new BreakpointManager(log: ctx.Get<ILogSink>(), clock: ctx.Get<IClock>()));
        // F251 / F252：转发侧规则闸（断点暂停 + 连接目标改写），与 UI 组合根同口径。
        registry.AddSingleton<IProxyRuleGate>(ctx => new ProxyRuleGate(ctx.Get<IRuleStore>()));
        registry.AddSingleton<IPacketSender>(ctx => new PacketSender(ctx.Get<IClock>()));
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
            ctx.Get<CaptureScopeController>()));
        registry.AddSingleton<SessionService>(ctx => new SessionService(
            ctx.Get<ISessionStore>(),
            ctx.Get<CaptureService>(),
            ctx.Get<IExporter>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<TrafficQueryService>()));
        registry.AddSingleton<TrafficQueryService>(ctx => new TrafficQueryService(ctx.Get<ISessionStore>(), ctx.Get<DissectorPipeline>()));
        registry.AddSingleton<PacketInspectionService>(ctx => new PacketInspectionService(ctx.Get<ISessionStore>(), ctx.Get<DissectorPipeline>()));
        registry.AddSingleton<FilterSearchService>(ctx => new FilterSearchService(
            ctx.Get<ISessionStore>(),
            ctx.Get<DissectorPipeline>(),
            ctx.Get<ISearchIndex>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<ExportService>(ctx => new ExportService(ctx.Get<SessionService>(), ctx.Get<IClock>()));
        registry.AddSingleton<PacketBinaryViewService>(ctx => new PacketBinaryViewService(ctx.Get<PacketInspectionService>()));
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
        registry.AddSingleton<ApplicationCatalogService>(ctx => new ApplicationCatalogService(ctx.Get<IApplicationCatalog>()));
        registry.AddSingleton<AppCaptureService>(ctx => new AppCaptureService(
            ctx.Get<ApplicationCatalogService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>(),
            ctx.Get<ICaptureScopeController>(),
            activeFilters: ctx.Get<CaptureScopeController>(),
            connectionOwners: ctx.Get<IConnectionOwnerProvider>(),
            etwOwners: ctx.Get<IEtwNetworkOwnerSource>()));
        registry.AddSingleton<ProxyService>(ctx => new ProxyService(
            ctx.Get<IProxyServer>(),
            ctx.Get<ICertificateAuthority>(),
            ctx.Get<ISystemProxy>(),
            ctx.Get<ILogSink>(),
            ctx.Get<IClock>(),
            ctx.Get<ProxySessionRecorder>(),
            ctx.Get<ExchangeBatchPump>()));
        registry.AddSingleton<RuleService>(ctx => new RuleService(ctx.Get<IRuleStore>(), ctx.Get<IBreakpointController>()));
        registry.AddSingleton<ReplayService>(ctx => new ReplayService(
            ctx.Get<IPacketSender>(),
            ctx.Get<ISessionStore>(),
            ctx.Get<PacketInspectionService>(),
            ctx.Get<TrafficQueryService>(),
            ctx.Get<IProxyServer>(),
            ctx.Get<IClock>()));
        registry.AddSingleton<IReplayEngine>(ctx => ctx.Get<ReplayService>());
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
        registry.AddSingleton<ImportCaptureFileUseCase>(ctx => new ImportCaptureFileUseCase(ctx.Get<SessionService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListSessionsUseCase>(ctx => new ListSessionsUseCase(ctx.Get<SessionService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<QueryPacketsUseCase>(ctx => new QueryPacketsUseCase(ctx.Get<TrafficQueryService>(), ctx.Get<UseCaseRunner>(), ctx.Get<FilterSearchService>()));
        registry.AddSingleton<SearchTrafficUseCase>(ctx => new SearchTrafficUseCase(ctx.Get<FilterSearchService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetPacketDetailUseCase>(ctx => new GetPacketDetailUseCase(ctx.Get<PacketInspectionService>(), ctx.Get<UseCaseRunner>(), ctx.Get<ClassificationService>()));
        registry.AddSingleton<ExportSessionUseCase>(ctx => new ExportSessionUseCase(ctx.Get<ExportService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ExportPayloadUseCase>(ctx => new ExportPayloadUseCase(ctx.Get<PayloadExportService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListFlowsUseCase>(ctx => new ListFlowsUseCase(ctx.Get<FollowStreamService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<FollowFlowUseCase>(ctx => new FollowFlowUseCase(ctx.Get<FollowStreamService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListExchangesUseCase>(ctx => new ListExchangesUseCase(ctx.Get<TrafficQueryService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetExchangeDetailUseCase>(ctx => new GetExchangeDetailUseCase(ctx.Get<TrafficQueryService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListNetworkInterfacesUseCase>(ctx => new ListNetworkInterfacesUseCase(ctx.Get<NetworkInterfaceService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListRunningAppsUseCase>(ctx => new ListRunningAppsUseCase(ctx.Get<ApplicationCatalogService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ListCapturableAppsUseCase>(ctx => new ListCapturableAppsUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<GetAppCaptureSummaryUseCase>(ctx => new GetAppCaptureSummaryUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<UpdateCaptureTargetsUseCase>(ctx => new UpdateCaptureTargetsUseCase(ctx.Get<AppCaptureService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<StartCaptureUseCase>(ctx => new StartCaptureUseCase(
            ctx.Get<CaptureService>(),
            ctx.Get<SessionService>(),
            ctx.Get<NetworkInterfaceService>(),
            ctx.Get<UseCaseRunner>(),
            ctx.Get<ApplicationCatalogService>(),
            ctx.Get<ProxyService>(),
            ctx.Get<AppCaptureService>()));
        registry.AddSingleton<EnsureCertificateUseCase>(ctx => new EnsureCertificateUseCase(ctx.Get<ProxyService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<ComposerService>(ctx => new ComposerService(ctx.Get<IPacketSender>(), ctx.Get<IClock>()));
        registry.AddSingleton<SendPacketsUseCase>(ctx => new SendPacketsUseCase(ctx.Get<ComposerService>(), ctx.Get<UseCaseRunner>()));
        registry.AddSingleton<IPackKnowledgeBase>(_ => new BuiltInKnowledgeBase());
        registry.AddSingleton<IPackTraitCatalog>(ctx => new PacketTraitCatalog(ctx.Get<ISessionStore>()));
        registry.AddSingleton<PackKnowledgeService>(ctx => new PackKnowledgeService(
            ctx.Get<IPackKnowledgeBase>(),
            ctx.Get<IPackTraitCatalog>(),
            ai: null,
            ctx.Get<IClock>(),
            ctx.Get<ILogSink>()));
        registry.AddSingleton<QueryPacketKnowledgeUseCase>(ctx => new QueryPacketKnowledgeUseCase(ctx.Get<PackKnowledgeService>(), ctx.Get<UseCaseRunner>()));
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
        registry.AddSingleton<ManageWeChatConsentUseCase>(ctx => new ManageWeChatConsentUseCase(ctx.Get<UseCaseRunner>(), ctx.Get<IWeChatComplianceGate>()));
    }
}
