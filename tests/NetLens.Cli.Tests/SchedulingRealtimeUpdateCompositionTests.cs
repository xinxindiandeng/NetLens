namespace NetLens.Cli.Tests;

using NetLens.Cli.Composition;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Scheduling;
using NetLens.Services.Realtime;
using NetLens.Services.Scheduling;
using NetLens.Services.Update;
using Xunit;

/// <summary>组合根显式装配校验：第四批的内核调度原语、实时/更新模块契约与四个服务可解析且可调用。</summary>
public sealed class SchedulingRealtimeUpdateCompositionTests
{
    [Fact]
    public async Task Build_ResolvesSchedulingRealtimeUpdateServicesAndContracts()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = CliComposition.Build(Path.Combine(root, "netlens.db"));
            Assert.NotNull(graph.Get<IWorkScheduler>());
            Assert.NotNull(graph.Get<IMemoryGovernor>());
            Assert.NotNull(graph.Get<IProcessSupervisor>());
            Assert.NotNull(graph.Get<IFaultReporter>());
            Assert.NotNull(graph.Get<IComponentHostRegistry>());
            Assert.NotNull(graph.Get<IModuleRegistry>());
            Assert.NotNull(graph.Get<ISrtpKeyProvider>());
            Assert.NotNull(graph.Get<IRealtimeSessionStore>());
            Assert.NotNull(graph.Get<IReleaseFeed>());
            Assert.NotNull(graph.Get<IUpdateDownloader>());
            Assert.NotNull(graph.Get<IUpdateManifestVerifier>());
            Assert.NotNull(graph.Get<IUpdatePackageReader>());
            Assert.NotNull(graph.Get<IUpdatePlanner>());
            Assert.NotNull(graph.Get<IUpdateSafetyEvaluator>());
            Assert.NotNull(graph.Get<IUpdateStager>());
            Assert.NotNull(graph.Get<IUpdateApplier>());
            Assert.NotNull(graph.Get<IUpdaterLauncher>());
            Assert.NotNull(graph.Get<IRollbackManager>());
            Assert.NotNull(graph.Get<IUpdateStateStore>());
            Assert.NotNull(graph.Get<IInstalledManifestStore>());
            Assert.NotNull(graph.Get<ISecretStore>());
            Assert.NotNull(graph.Get<IHotSwapCoordinator>());

            var scheduler = graph.Get<RuntimeSchedulerService>();
            var realtime = graph.Get<RealtimeService>();
            var update = graph.Get<UpdateService>();
            var hotSwap = graph.Get<HotSwapService>();
            Assert.NotNull(scheduler);
            Assert.NotNull(realtime);
            Assert.NotNull(update);
            Assert.NotNull(hotSwap);

            var modules = graph.Get<IModuleRegistry>();
            Assert.Contains(modules.Descriptors, descriptor => descriptor.Id == "realtime");
            Assert.Contains(modules.Descriptors, descriptor => descriptor.Id == "update");
            Assert.Null(await realtime.GetSessionAsync(1, ct));
            Assert.Empty(await realtime.ListSessionsAsync(1, ct));
            Assert.Empty(await hotSwap.ListComponentsAsync(ct));
            await scheduler.WarmupAsync(ct);
            Assert.NotNull(await update.GetStateAsync(ct));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }
}
