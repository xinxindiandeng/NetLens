namespace NetLens.Services.Tests;

using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Modules.Classification;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;
using NetLens.Modules.Storage;
using NetLens.Modules.Storage.Sqlite;
using NetLens.Services.Binary;
using NetLens.Services.Capture;
using NetLens.Services.Classification;
using NetLens.Services.Exporting;
using NetLens.Services.Filtering;
using NetLens.Services.Follow;
using NetLens.Services.Query;
using NetLens.Services.Session;

/// <summary>测试宿主：按真实依赖方向手工装配服务与用例（不依赖 CLI 组合根）；可切换内存库或 SQLite 文件库。</summary>
internal sealed class TestHost : IDisposable
{
    private readonly IDisposable _storeOwner;

    public TestHost(
        ICaptureSourceFactory? extraFactory = null,
        string? databasePath = null,
        IApplicationCatalog? applications = null,
        IConnectionOwnerProvider? connectionOwners = null,
        IEtwNetworkOwnerSource? etwOwners = null,
        IAppEventBus? events = null)
    {
        Pool = new PacketBufferPool();
        if (databasePath is null)
        {
            var memory = new InMemorySessionStore();
            Store = memory;
            _storeOwner = memory;
        }
        else
        {
            var sqlite = new SqliteSessionStore(databasePath, Pool);
            Store = sqlite;
            _storeOwner = sqlite;
        }

        Pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        var factories = new List<ICaptureSourceFactory> { new FileCaptureSourceFactory() };
        if (extraFactory is not null)
        {
            factories.Add(extraFactory);
        }

        var registry = new CaptureSourceRegistry(factories);
        Flows = new FlowTable();
        Scopes = new CaptureScopeController();
        Capture = new CaptureService(Store, registry, Pool, Pipeline, Flows, applications: applications, connectionOwners: connectionOwners, etwOwners: etwOwners, scopes: Scopes, events: events);
        var exporter = new PcapngWriter(Store);
        Query = new TrafficQueryService(Store, Pipeline);
        Sessions = new SessionService(Store, Capture, exporter, query: Query);
        Inspection = new PacketInspectionService(Store, Pipeline);
        Binary = new PacketBinaryViewService(Inspection);
        Filters = new FilterSearchService(Store, Pipeline);
        Export = new ExportService(Sessions);
        Follow = new FollowStreamService(Store, Pipeline);
        Payload = new PayloadExportService(Binary, Follow);
        var colorEngine = new ColorRuleEngine(DefaultColorRules.Create(), expression =>
        {
            var compiled = Filters.Compile(expression);
            return compiled.IsSuccess ? compiled.Value : null;
        });
        Classification = new ClassificationService(
            Store,
            Pipeline,
            new ClassificationPipeline(ClassificationModule.CreateDefaultClassifiers()),
            colorEngine);
        Runner = new UseCaseRunner();
    }

    public ISessionStore Store { get; }

    public PacketBufferPool Pool { get; }

    public DissectorPipeline Pipeline { get; }

    public FlowTable Flows { get; }

    public CaptureScopeController Scopes { get; }

    public CaptureService Capture { get; }

    public SessionService Sessions { get; }

    public TrafficQueryService Query { get; }

    public PacketInspectionService Inspection { get; }

    public PacketBinaryViewService Binary { get; }

    public FilterSearchService Filters { get; }

    public ExportService Export { get; }

    public FollowStreamService Follow { get; }

    public PayloadExportService Payload { get; }

    public ClassificationService Classification { get; }

    public UseCaseRunner Runner { get; }

    public ImportCaptureFileUseCase ImportUseCase() => new(Sessions, Runner);

    public ListSessionsUseCase ListUseCase() => new(Sessions, Runner);

    public QueryPacketsUseCase QueryUseCase() => new(Query, Runner, Filters);

    public GetPacketDetailUseCase DetailUseCase() => new(Inspection, Runner, Classification);

    public ExportSessionUseCase ExportUseCase() => new(Export, Runner);

    public ExportPayloadUseCase ExportPayloadUseCase() => new(Payload, Runner);

    public ListFlowsUseCase ListFlowsUseCase() => new(Follow, Runner);

    public FollowFlowUseCase FollowUseCase() => new(Follow, Runner);

    public ListExchangesUseCase ListExchangesUseCase() => new(Query, Runner);

    public GetExchangeDetailUseCase ExchangeDetailUseCase() => new(Query, Runner);

    public ListProtocolToolsUseCase ListToolsUseCase() => new(Runner);

    public RunProtocolToolUseCase RunToolUseCase() => new(Runner);

    public GetPacketHexUseCase PacketHexUseCase() => new(Inspection, Runner);

    public void Dispose() => _storeOwner.Dispose();
}
